using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>
/// Recebe as leituras do agente: atualiza o estado atual, abre/fecha registros de queda,
/// dispara avisos (link da unidade, equipamento crítico) e atualiza os painéis.
/// </summary>
public sealed class IngestionService(AppDb db, StatusBroadcaster broadcaster, NotificationQueue notifications, SlaTracker sla)
{
    public async Task IngestAsync(Guid tenantId, IReadOnlyList<DeviceReading> readings, CancellationToken ct = default)
    {
        if (readings.Count == 0) return;

        var ids = readings.Select(r => r.DeviceId).ToHashSet();
        var devices = await db.Devices.Include(d => d.State).Include(d => d.Site)
            .Where(d => d.TenantId == tenantId && ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);

        // Estado dos gateways antes da mudança (para decidir se um equipamento estava "sem acesso").
        var siteIds = devices.Values.Select(d => d.SiteId).ToHashSet();
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var scope = await MonitoringScope.LoadAsync(db, tenantId, ct);
        var links = await SiteLinks.LoadAsync(db, tenantId, siteIds, scope, ct);
        var gatewayIds = siteIds.SelectMany(links.AllLinksOf).Select(l => l.Id).ToList();
        var gatewayStates = await db.DeviceStates.Where(s => gatewayIds.Contains(s.DeviceId))
            .ToDictionaryAsync(s => s.DeviceId, s => (s.Status, s.Since), ct);

        var now = DateTimeOffset.UtcNow;
        var maintenance = await MaintenanceScope.LoadAsync(db, tenantId, now, ct);

        // Configuração de SLA garantida antes de mexer no estado: criá-la salva no banco, e isso não deve
        // gravar pela metade as mudanças deste lote.
        if (readings.Any(r => devices.TryGetValue(r.DeviceId, out var d) && (d.State?.Status ?? DeviceStatus.Unknown) != r.Status))
            await SlaSettingsStore.GetOrCreateAsync(db, tenantId, now, ct);

        var changes = new List<(Device Device, DeviceStatus Old, DeviceStatus New, string? Reason, DateTimeOffset OldSince)>();
        var traffic = new List<(Device Device, LinkTraffic Traffic, TrafficEvent Event, DateTimeOffset? FullSince)>();

        foreach (var r in readings)
        {
            if (!devices.TryGetValue(r.DeviceId, out var device)) continue; // removido no meio do caminho

            var state = device.State;
            if (state is null)
            {
                state = new DeviceState { DeviceId = device.Id, TenantId = tenantId, Status = DeviceStatus.Unknown, Since = r.Since };
                db.DeviceStates.Add(state);
                device.State = state;
            }

            var old = state.Status;
            var oldSince = state.Since;
            state.Status = r.Status;
            state.Reason = r.Reason;
            state.LatencyMs = r.LatencyMs;
            state.LossPercent = r.LossPercent;
            state.LastUpdate = now;
            state.DetailsJson = r.Details is null ? null : JsonSerializer.Serialize(r.Details, JsonDefaults.Options);
            if (old != r.Status) state.Since = r.Since;
            if (r.Details?.System is { } sys) ApplySystemInfo(state, sys, now);
            if (r.Details?.Traffic is { } tr && device.IsLink && LinkTrafficRecorder.IsNew(state, tr, now))
            {
                var fullSince = state.TrafficAboveSince;
                var ev = LinkTrafficRecorder.Apply(state, device, tr, maintenance.Covers(device));
                traffic.Add((device, tr, ev, fullSince));
            }

            if (old != r.Status) changes.Add((device, old, r.Status, r.Reason, oldSince));
        }

        foreach (var c in changes) await RecordOutageAsync(tenantId, c.Device, c.New, c.Reason, now, ct);
        // IsGateway = link MONITORADO da filial (um link desativado/fora do escopo não abre incidente de operadora).
        await sla.ApplyAsync(tenantId,
            changes.Select(c => new SlaChange(c.Device, c.Old, c.New,
                links.LinksOf(c.Device.SiteId).Any(l => l.Id == c.Device.Id))).ToList(),
            now, ct, scope, links, maintenance);
        await db.SaveChangesAsync(ct);
        foreach (var t in traffic) await LinkTrafficRecorder.AddSampleAsync(db, tenantId, t.Device.Id, t.Traffic, ct);

        // Status combinado dos links de cada filial antes e depois do lote inteiro (vários links podem mudar juntos).
        // Status de um link depois do lote: o gravado agora (se veio leitura dele), senão o de antes do lote.
        DeviceStatus? StatusAfter(Guid id) => devices.TryGetValue(id, out var ld) && ld.State is { } st
            ? st.Status
            : gatewayStates.TryGetValue(id, out var b) ? b.Status : null;
        var linksBefore = new Dictionary<Guid, DeviceStatus?>();
        var linksAfter = new Dictionary<Guid, DeviceStatus?>();
        foreach (var siteId in siteIds)
        {
            linksBefore[siteId] = links.Combined(siteId, id => gatewayStates.TryGetValue(id, out var b) ? b.Status : null);
            linksAfter[siteId] = links.Combined(siteId, StatusAfter);
        }

        // Manutenção programada: filial em manutenção não avisa nada; link/equipamento em manutenção não avisa.
        foreach (var g in changes.Where(c => links.IsLink(c.Device.Id) && !maintenance.Covers(c.Device)).GroupBy(c => c.Device.SiteId))
            QueueLinkNotifications(tenantId, g.Key, g.ToList(), sites, links, gatewayStates, StatusAfter,
                linksBefore.GetValueOrDefault(g.Key), linksAfter.GetValueOrDefault(g.Key), now);
        foreach (var c in changes.Where(c => !links.IsLink(c.Device.Id)))
        {
            // Equipamento atrás dos links não gera aviso próprio se a filial estava sem link antes do lote ou ficou
            // sem link nele (o aviso do link já cobre). Com um link ainda no ar, os equipamentos avisam normalmente.
            var siteWithoutLink = linksBefore.GetValueOrDefault(c.Device.SiteId) == DeviceStatus.Down
                || linksAfter.GetValueOrDefault(c.Device.SiteId) == DeviceStatus.Down;
            // "Pode ficar desligado" (notebook): ligar/desligar não gera aviso.
            if (!siteWithoutLink && !c.Device.MayBeOff && !maintenance.Covers(c.Device)) QueueDeviceNotification(tenantId, c, sites, now);
        }
        foreach (var t in traffic.Where(t => t.Event != TrafficEvent.None))
            QueueTrafficNotification(tenantId, t.Device, t.Traffic, t.Event, t.FullSince, sites, links, now);
        broadcaster.RequestUpdate(tenantId);
    }

    /// <summary>"Link quase cheio" (Atenção) e "Link normal de novo".</summary>
    private void QueueTrafficNotification(Guid tenantId, Device d, LinkTraffic t, TrafficEvent ev, DateTimeOffset? fullSince,
        Dictionary<Guid, Site> sites, SiteLinks links, DateTimeOffset now)
    {
        var siteName = sites.GetValueOrDefault(d.SiteId)?.Name ?? "?";
        var provider = links.ProviderName(d.Id);
        var who = string.IsNullOrWhiteSpace(provider) ? siteName : $"{siteName} ({provider})";
        var usage = LinkTrafficRecorder.Describe(t.InMbps, t.OutMbps, d.BandwidthMbps);
        if (ev == TrafficEvent.Full)
            notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.LinkFull, siteName, $"Link quase cheio – {who}",
                $"{d.Name}: {usage}, acima de {TrafficRules.FullPercent}% há {(int)TrafficRules.FullAfter.TotalMinutes} min.",
                now, "traffic:" + d.Id, d.SiteId, AlertLevel.Warning));
        else
            notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.LinkFullOk, siteName, $"Link normal de novo – {who}",
                fullSince is { } since ? $"{d.Name}: {usage}. Ficou cheio por {Format.Duration(t.At - since)}." : $"{d.Name}: {usage}.",
                now, "traffic:" + d.Id, d.SiteId, AlertLevel.Warning));
    }

    /// <summary>
    /// Avisos dos links de uma filial. Decide pelo combinado antes/depois do lote: filial ficou sem nenhum link →
    /// um único "LINK FORA" (Crítico); voltou a ter link → um único "Link normalizado"; queda/volta de um link com
    /// outro no ar → aviso Alto do próprio link ("Link principal fora – ... no backup (operadora)" / "Link backup fora").
    /// </summary>
    private void QueueLinkNotifications(Guid tenantId, Guid siteId,
        List<(Device Device, DeviceStatus Old, DeviceStatus New, string? Reason, DateTimeOffset OldSince)> siteChanges,
        Dictionary<Guid, Site> sites, SiteLinks links, Dictionary<Guid, (DeviceStatus Status, DateTimeOffset Since)> before,
        Func<Guid, DeviceStatus?> statusAfter, DeviceStatus? combinedBefore, DeviceStatus? combinedAfter, DateTimeOffset now)
    {
        var siteName = sites.GetValueOrDefault(siteId)?.Name ?? "?";
        var monitored = links.LinksOf(siteId);
        // Link fora do monitoramento (desativado / grupo não monitorado) não avisa.
        var changes = siteChanges.Where(c => monitored.Any(l => l.Id == c.Device.Id)).ToList();
        if (changes.Count == 0) return;

        if (combinedBefore != DeviceStatus.Down && combinedAfter == DeviceStatus.Down)
        {
            var fell = changes.Where(c => c.New == DeviceStatus.Down).ToList();
            var detail = fell.Count == 1
                ? $"{fell[0].Device.Name} ({fell[0].Device.Ip}) sem resposta. {fell[0].Reason}".Trim()
                : string.Join(", ", fell.Select(c => $"{c.Device.Name} ({c.Device.Ip})")) + " sem resposta.";
            notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.LinkDown, siteName,
                $"LINK FORA – {siteName}", detail, now, SiteId: siteId));
            return;
        }
        if (combinedBefore == DeviceStatus.Down && combinedAfter != DeviceStatus.Down)
        {
            // Sem link desde a queda do último link (o mais recente entre os "fora desde" anteriores).
            var downSince = monitored.Select(l => before.TryGetValue(l.Id, out var b) ? b.Since : now).Max();
            notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.LinkUp, siteName,
                $"Link normalizado – {siteName}", $"Fora por {Format.Duration(now - downSince)}.", now, SiteId: siteId));
            return;
        }
        if (combinedAfter == DeviceStatus.Down) return; // filial continua sem link: o aviso já foi dado

        // "No backup" só quando nenhum link principal segue no ar e algum backup segue (mesma regra do painel).
        var onAir = monitored.Where(l => statusAfter(l.Id) is DeviceStatus.Up or DeviceStatus.Degraded).ToList();
        var backupOnAir = onAir.Any(l => l.LinkRole == LinkRole.Primary) ? null
            : onAir.FirstOrDefault(l => l.LinkRole == LinkRole.Backup);

        foreach (var c in changes)
        {
            var d = c.Device;
            var role = d.LinkRole == LinkRole.Backup ? "backup" : "principal";
            var label = $"{d.Name} ({d.Ip})";
            var duration = now - c.OldSince;
            if (c.New == DeviceStatus.Down)
            {
                string title;
                if (d.LinkRole == LinkRole.Backup) title = $"Link backup fora – {siteName}";
                else
                {
                    var provider = backupOnAir is null ? null : links.ProviderName(backupOnAir.Id);
                    // Outro principal no ar, ou nenhum link no ar (ex.: ainda desconhecido): não diz "no backup".
                    title = backupOnAir is null ? $"Link principal fora – {siteName}"
                        : string.IsNullOrWhiteSpace(provider) ? $"Link principal fora – {siteName} no backup"
                        : $"Link principal fora – {siteName} no backup ({provider})";
                }
                notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DeviceDown, siteName, title,
                    $"{label} sem resposta. {c.Reason}".Trim(), now, d.Id.ToString(), siteId, AlertLevel.High));
            }
            else if (c.Old == DeviceStatus.Down && c.New is DeviceStatus.Up or DeviceStatus.Degraded)
                notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DeviceUp, siteName,
                    $"Link {role} normalizado – {siteName}", $"{label} – fora por {Format.Duration(duration)}.", now,
                    d.Id.ToString(), siteId, AlertLevel.High));
            else if (c.New == DeviceStatus.Degraded && c.Old is DeviceStatus.Up or DeviceStatus.Unknown)
                notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DeviceDegraded, siteName,
                    $"Link instável – {siteName}", $"{label}. {c.Reason}".Trim(), now, d.Id.ToString(), siteId, AlertLevel.Warning));
            else if (c.Old == DeviceStatus.Degraded && c.New == DeviceStatus.Up)
                notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DeviceUp, siteName,
                    $"Link estável de novo – {siteName}", $"{label} – instável por {Format.Duration(duration)}.", now,
                    d.Id.ToString(), siteId, AlertLevel.Warning));
        }
    }

    private async Task RecordOutageAsync(Guid tenantId, Device device, DeviceStatus status, string? reason,
        DateTimeOffset now, CancellationToken ct)
    {
        var open = await db.Outages.Where(o => o.DeviceId == device.Id && o.EndedAt == null).ToListAsync(ct);
        foreach (var o in open) o.EndedAt = now;

        if (status is DeviceStatus.Down or DeviceStatus.Degraded)
        {
            db.Outages.Add(new Outage
            {
                TenantId = tenantId, DeviceId = device.Id, SiteId = device.SiteId,
                Status = status, Reason = reason, StartedAt = now,
            });
        }
    }

    private void QueueDeviceNotification(Guid tenantId,
        (Device Device, DeviceStatus Old, DeviceStatus New, string? Reason, DateTimeOffset OldSince) c,
        Dictionary<Guid, Site> sites, DateTimeOffset now)
    {
        var d = c.Device;
        var siteName = sites.GetValueOrDefault(d.SiteId)?.Name ?? "?";
        var wentDown = c.New == DeviceStatus.Down;
        var cameBack = c.Old == DeviceStatus.Down && c.New is DeviceStatus.Up or DeviceStatus.Degraded;
        var degraded = c.New == DeviceStatus.Degraded && c.Old is DeviceStatus.Up or DeviceStatus.Unknown;
        var degradeCleared = c.Old == DeviceStatus.Degraded && c.New == DeviceStatus.Up;
        var duration = now - c.OldSince;

        var label = $"{siteName}{(string.IsNullOrWhiteSpace(d.Sector) ? "" : " – " + d.Sector)} · {d.Name} ({d.Ip})";
        // Crítico = equipamento marcado como crítico; Alto = qualquer outro fora; Atenção = problema leve.
        var downLevel = d.IsCritical ? AlertLevel.Critical : AlertLevel.High;
        if (wentDown)
            notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DeviceDown, siteName,
                d.IsCritical ? "Equipamento crítico fora" : "Equipamento fora", $"{label}. {c.Reason}".Trim(), now,
                d.Id.ToString(), d.SiteId, downLevel));
        else if (cameBack)
            notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DeviceUp, siteName,
                "Equipamento normalizado", $"{label} – fora por {Format.Duration(duration)}.", now, d.Id.ToString(), d.SiteId, downLevel));
        else if (degraded)
            notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DeviceDegraded, siteName,
                "Atenção", $"{label}. {c.Reason}".Trim(), now, d.Id.ToString(), d.SiteId, AlertLevel.Warning));
        else if (degradeCleared)
            notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DeviceUp, siteName,
                "Problema resolvido", $"{label} – por {Format.Duration(duration)}.", now, d.Id.ToString(), d.SiteId, AlertLevel.Warning));
    }

    /// <summary>Grava a leitura SNMP de sistema (modelo, firmware, quando ligou), cortando textos e datas absurdas.</summary>
    public static void ApplySystemInfo(DeviceState state, DeviceSystemInfo sys, DateTimeOffset now)
    {
        static string? Cut(string? v, int max)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            v = v.Trim();
            return v.Length <= max ? v : v[..max];
        }
        state.SysDescription = Cut(sys.Description, 300);
        state.SysModel = Cut(sys.Model, 120);
        state.Firmware = Cut(sys.Firmware ?? FirmwareRules.ExtractVersion(sys.Description), 120);
        state.BootAt = sys.BootAt is { } b && b <= now.AddMinutes(10) && b.Year >= 2000 ? b.ToUniversalTime() : null;
        state.SysInfoAt = now;
    }
}

public static class Format
{
    public static string Duration(TimeSpan t)
    {
        if (t.TotalMinutes < 1) return $"{Math.Max(1, (int)t.TotalSeconds)} s";
        if (t.TotalHours < 1) return $"{(int)t.TotalMinutes} min";
        if (t.TotalDays < 1) return $"{(int)t.TotalHours} h {t.Minutes:00} min";
        return $"{(int)t.TotalDays} d {t.Hours} h";
    }
}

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
            .ToDictionaryAsync(s => s.DeviceId, s => s.Status, ct);

        var now = DateTimeOffset.UtcNow;

        // Configuração de SLA garantida antes de mexer no estado: criá-la salva no banco, e isso não deve
        // gravar pela metade as mudanças deste lote.
        if (readings.Any(r => devices.TryGetValue(r.DeviceId, out var d) && (d.State?.Status ?? DeviceStatus.Unknown) != r.Status))
            await SlaSettingsStore.GetOrCreateAsync(db, tenantId, now, ct);

        var changes = new List<(Device Device, DeviceStatus Old, DeviceStatus New, string? Reason, DateTimeOffset OldSince)>();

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

            if (old != r.Status) changes.Add((device, old, r.Status, r.Reason, oldSince));
        }

        foreach (var c in changes) await RecordOutageAsync(tenantId, c.Device, c.New, c.Reason, now, ct);
        await sla.ApplyAsync(tenantId,
            changes.Select(c => new SlaChange(c.Device, c.Old, c.New, links.IsLink(c.Device.Id))).ToList(),
            now, ct);
        await db.SaveChangesAsync(ct);

        foreach (var c in changes) QueueNotification(tenantId, c, sites, links, gatewayStates, now);
        broadcaster.RequestUpdate(tenantId);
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

    private void QueueNotification(Guid tenantId,
        (Device Device, DeviceStatus Old, DeviceStatus New, string? Reason, DateTimeOffset OldSince) c,
        Dictionary<Guid, Site> sites, SiteLinks links, Dictionary<Guid, DeviceStatus> gatewayStatesBefore, DateTimeOffset now)
    {
        var d = c.Device;
        var site = sites.GetValueOrDefault(d.SiteId);
        var siteName = site?.Name ?? "?";
        var isGateway = links.IsLink(d.Id);
        var wentDown = c.New == DeviceStatus.Down;
        var cameBack = c.Old == DeviceStatus.Down && c.New is DeviceStatus.Up or DeviceStatus.Degraded;
        var degraded = c.New == DeviceStatus.Degraded && c.Old is DeviceStatus.Up or DeviceStatus.Unknown;
        var degradeCleared = c.Old == DeviceStatus.Degraded && c.New == DeviceStatus.Up;
        var duration = now - c.OldSince;

        if (isGateway)
        {
            if (wentDown)
                notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.LinkDown, siteName,
                    $"LINK FORA – {siteName}", $"{d.Name} ({d.Ip}) sem resposta. {c.Reason}".Trim(), now, SiteId: d.SiteId));
            else if (cameBack)
                notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.LinkUp, siteName,
                    $"Link normalizado – {siteName}", $"Fora por {Format.Duration(duration)}.", now, SiteId: d.SiteId));
            else if (degraded)
                notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DeviceDegraded, siteName,
                    $"Link instável – {siteName}", $"{d.Name} ({d.Ip}). {c.Reason}".Trim(), now, d.Id.ToString(), d.SiteId, AlertLevel.Warning));
            else if (degradeCleared)
                notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DeviceUp, siteName,
                    $"Link estável de novo – {siteName}", $"{d.Name} ({d.Ip}) – instável por {Format.Duration(duration)}.", now,
                    d.Id.ToString(), d.SiteId, AlertLevel.Warning));
            return;
        }

        // Equipamento atrás de um link fora não gera aviso próprio (o aviso do link já cobre).
        // Um link conta como fora se estava fora antes deste lote ou ficou fora nele.
        DeviceStatus? LinkStatus(Guid id)
        {
            var before = gatewayStatesBefore.TryGetValue(id, out var b) ? b : (DeviceStatus?)null;
            var nowStatus = db.ChangeTracker.Entries<DeviceState>().FirstOrDefault(e => e.Entity.DeviceId == id)?.Entity.Status;
            return before == DeviceStatus.Down || nowStatus == DeviceStatus.Down ? DeviceStatus.Down : nowStatus ?? before;
        }
        var gwDown = links.Combined(d.SiteId, LinkStatus) == DeviceStatus.Down;
        if (gwDown) return;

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

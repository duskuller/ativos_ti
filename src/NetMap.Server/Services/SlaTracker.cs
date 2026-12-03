using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>
/// Mudança de estado vista pela ingestão, com a informação de que o equipamento é o link da unidade.
/// <c>Old == Unknown</c> = primeira observação do equipamento (o servidor só grava Unknown no estado recém-criado;
/// o agente nunca envia Unknown): não abre incidente, porque o problema pode ser anterior ao monitoramento.
/// </summary>
public sealed record SlaChange(Device Device, DeviceStatus Old, DeviceStatus New, bool IsGateway);

/// <summary>
/// Abre, escala, absorve e encerra incidentes de SLA a partir das mudanças de estado.
/// Cancelamento (equipamento excluído/desativado/fora do escopo) fica em <see cref="SlaCancellation"/>.
/// Não chama SaveChanges: quem salva é a ingestão (tudo na mesma transação).
/// Sempre filtra pela empresa recebida (a ingestão roda sem filtro de empresa).
/// </summary>
public sealed class SlaTracker(AppDb db)
{
    /// <summary>Incidentes de equipamentos abertos até 2 min antes da queda do link são atribuídos ao link.</summary>
    public static readonly TimeSpan AbsorbWindow = TimeSpan.FromMinutes(2);

    public async Task ApplyAsync(Guid tenantId, IReadOnlyList<SlaChange> changes, DateTimeOffset now, CancellationToken ct)
    {
        if (changes.Count == 0) return;

        var siteIds = changes.Select(c => c.Device.SiteId).ToHashSet();
        var deviceIds = changes.Select(c => c.Device.Id).ToHashSet();
        var sites = await db.Sites.Where(s => s.TenantId == tenantId && siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var gatewayIds = sites.Values.Where(s => s.GatewayDeviceId != null).Select(s => s.GatewayDeviceId!.Value).ToList();
        // Carrega os estados dos gateways para o Local (os já rastreados mantêm os valores deste lote).
        await db.DeviceStates.Where(s => s.TenantId == tenantId && gatewayIds.Contains(s.DeviceId)).LoadAsync(ct);
        var gateways = await db.Devices.AsNoTracking()
            .Where(d => d.TenantId == tenantId && gatewayIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);

        var open = await db.SlaIncidents
            .Where(i => i.TenantId == tenantId && i.State == SlaIncidentState.Open
                        && (siteIds.Contains(i.SiteId) || deviceIds.Contains(i.DeviceId)))
            .ToListAsync(ct);

        var scope = await MonitoringScope.LoadAsync(db, tenantId, ct);
        SlaSettings? settings = null;
        async Task<SlaSettings> Settings() => settings ??= await SlaSettingsStore.GetOrCreateAsync(db, tenantId, now, ct);

        // Link fora = gateway MONITORADO em Down. Um gateway desativado/fora do escopo pode ter ficado gravado como Down
        // (o agente parou de verificá-lo) e não pode silenciar a filial inteira.
        bool LinkDown(Guid siteId, Guid deviceId) =>
            sites.GetValueOrDefault(siteId)?.GatewayDeviceId is { } gid && gid != deviceId
            && gateways.TryGetValue(gid, out var gw) && scope.IsMonitored(gw)
            && db.DeviceStates.Local.FirstOrDefault(s => s.DeviceId == gid)?.Status == DeviceStatus.Down;

        void Close(SlaIncident inc)
        {
            // Carência da volta do link: o equipamento que só demorou a reconectar (até 2 min) não é incidente da TI.
            inc.State = inc.OpenedByLinkReturn && now - inc.StartedAt <= AbsorbWindow
                ? SlaIncidentState.Absorbed : SlaIncidentState.Resolved;
            inc.EndedAt = now;
            open.Remove(inc);
        }

        async Task Open(Device d, DeviceStatus status, bool isGateway, bool byLinkReturn = false)
        {
            var s = await Settings();
            var level = SlaRules.LevelFor(isGateway, d.IsCritical, status);
            var inc = new SlaIncident
            {
                TenantId = tenantId, DeviceId = d.Id, SiteId = d.SiteId, DeviceName = d.Name,
                Level = level, Cause = isGateway ? SlaCause.Operadora : SlaCause.Ti,
                StartedAt = now, State = SlaIncidentState.Open,
                TargetMinutes = SlaRules.TargetFor(level, s.CriticalMinutes, s.HighMinutes, s.WarningMinutes),
                Calendar = s.ToCalendar().Serialize(), OpenedByLinkReturn = byLinkReturn,
            };
            db.SlaIncidents.Add(inc);
            open.Add(inc);
        }

        void Absorb(Guid siteId, Guid gatewayId)
        {
            foreach (var i in open.Where(i => i.SiteId == siteId && i.DeviceId != gatewayId && i.StartedAt >= now - AbsorbWindow).ToList())
            {
                i.State = SlaIncidentState.Absorbed;
                i.EndedAt = now;
                open.Remove(i);
            }
        }

        async Task LinkReturned(Guid siteId, Guid gatewayId)
        {
            // Equipamentos que continuam com problema depois da volta do link ganham incidente próprio.
            var devices = await db.Devices.Include(d => d.State)
                .Where(d => d.TenantId == tenantId && d.SiteId == siteId && d.Id != gatewayId && d.Enabled)
                .ToListAsync(ct);
            foreach (var d in devices)
            {
                if (d.State?.Status is not (DeviceStatus.Down or DeviceStatus.Degraded)) continue;
                if (!scope.IsMonitored(d) || open.Any(i => i.DeviceId == d.Id)) continue;
                await Open(d, d.State.Status, isGateway: false, byLinkReturn: true);
            }
        }

        // Gateways primeiro: a queda/volta do link decide o que acontece com os demais do lote.
        foreach (var c in changes.OrderByDescending(c => c.IsGateway))
        {
            var d = c.Device;
            var existing = open.FirstOrDefault(i => i.DeviceId == d.Id);

            if (c.IsGateway && c.Old == DeviceStatus.Down && c.New is DeviceStatus.Up or DeviceStatus.Degraded)
            {
                if (c.New == DeviceStatus.Up && existing is not null)
                {
                    Close(existing);
                    existing = null;
                }
                await LinkReturned(d.SiteId, d.Id);
                if (c.New == DeviceStatus.Up) continue;
            }

            switch (c.New)
            {
                case DeviceStatus.Up:
                    // Sem incidente aberto não faz nada (ex.: equipamento reativado não ressuscita incidente cancelado).
                    if (existing is not null) Close(existing);
                    break;

                case DeviceStatus.Down or DeviceStatus.Degraded:
                    if (existing is not null)
                    {
                        var level = SlaRules.LevelFor(c.IsGateway, d.IsCritical, c.New);
                        // Com o link da filial fora, a piora do equipamento é efeito do link: não encurta o prazo da TI.
                        if (SlaRules.IsStricter(level, existing.Level) && (c.IsGateway || !LinkDown(d.SiteId, d.Id)))
                        {
                            var s = await Settings();
                            existing.Level = level;
                            existing.EscalatedAt = now;
                            existing.EscalatedTargetMinutes = SlaRules.TargetFor(level, s.CriticalMinutes, s.HighMinutes, s.WarningMinutes);
                        }
                    }
                    else
                    {
                        if (!scope.IsMonitored(d)) break;
                        if (!c.IsGateway && LinkDown(d.SiteId, d.Id)) break; // o incidente do link já cobre
                        if (c.Old == DeviceStatus.Unknown) break; // primeira observação: problema pode ser anterior ao monitoramento
                        await Open(d, c.New, c.IsGateway);
                    }
                    if (c.IsGateway && c.New == DeviceStatus.Down && c.Old != DeviceStatus.Down && scope.IsMonitored(d))
                        Absorb(d.SiteId, d.Id);
                    break;

                // Unknown/Unreachable: não abre nem fecha (o incidente segue aberto).
            }
        }
    }
}

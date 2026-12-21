using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>
/// Mudança de estado vista pela ingestão. <c>IsGateway</c> = o equipamento é um link MONITORADO da filial (uma filial
/// pode ter vários: principal e backup).
/// <c>Old == Unknown</c> = primeira observação do equipamento (o servidor só grava Unknown no estado recém-criado;
/// o agente nunca envia Unknown): não abre incidente, porque o problema pode ser anterior ao monitoramento.
/// </summary>
public sealed record SlaChange(Device Device, DeviceStatus Old, DeviceStatus New, bool IsGateway);

/// <summary>
/// Abre, escala, absorve e encerra incidentes de SLA a partir das mudanças de estado. Com vários links por filial,
/// absorção, bloqueio de escalonamento e "volta do link" usam "filial sem nenhum link no ar" (combinado Down).
/// Cancelamento (equipamento excluído/desativado/fora do escopo) fica em <see cref="SlaCancellation"/>.
/// Não chama SaveChanges: quem salva é a ingestão (tudo na mesma transação).
/// Sempre filtra pela empresa recebida (a ingestão roda sem filtro de empresa).
/// </summary>
public sealed class SlaTracker(AppDb db)
{
    /// <summary>Incidentes de equipamentos abertos até 2 min antes da queda do link são atribuídos ao link.</summary>
    public static readonly TimeSpan AbsorbWindow = TimeSpan.FromMinutes(2);

    /// <param name="scope">"O que monitorar" já carregado pela ingestão (opcional: senão carrega).</param>
    /// <param name="links">Links das filiais do lote já carregados pela ingestão (opcional: senão carrega).</param>
    public async Task ApplyAsync(Guid tenantId, IReadOnlyList<SlaChange> changes, DateTimeOffset now, CancellationToken ct,
        MonitoringScope? scope = null, SiteLinks? links = null, MaintenanceScope? maintenance = null)
    {
        if (changes.Count == 0) return;
        // Em manutenção programada (equipamento ou filial): não abre incidente (fechar/escalar segue normal).
        maintenance ??= await MaintenanceScope.LoadAsync(db, tenantId, now, ct);

        var siteIds = changes.Select(c => c.Device.SiteId).ToHashSet();
        var deviceIds = changes.Select(c => c.Device.Id).ToHashSet();
        scope ??= await MonitoringScope.LoadAsync(db, tenantId, ct);
        links ??= await SiteLinks.LoadAsync(db, tenantId, siteIds, scope, ct);
        var linkIds = siteIds.SelectMany(links.LinksOf).Select(l => l.Id).ToHashSet();
        // Carrega os estados dos links para o Local (os já rastreados mantêm os valores deste lote).
        await db.DeviceStates.Where(s => s.TenantId == tenantId && linkIds.Contains(s.DeviceId)).LoadAsync(ct);

        // Status dos links DEPOIS do lote inteiro (a ingestão já gravou no estado rastreado) e ANTES dele (o Old da mudança).
        var after = db.DeviceStates.Local.Where(s => linkIds.Contains(s.DeviceId)).ToDictionary(s => s.DeviceId, s => s.Status);
        var oldOf = changes.GroupBy(c => c.Device.Id).ToDictionary(g => g.Key, g => g.First().Old);
        DeviceStatus? StatusAfter(Guid id) => after.TryGetValue(id, out var st) ? st : null;
        DeviceStatus? StatusBefore(Guid id) => oldOf.TryGetValue(id, out var st) ? st : StatusAfter(id);

        // Combinado dos links MONITORADOS da filial (SiteLinks só combina os monitorados). Um link desativado/fora do
        // escopo pode ter ficado gravado como Down (o agente parou de verificá-lo) e não pode silenciar a filial inteira.
        var combinedBefore = siteIds.ToDictionary(id => id, id => links.Combined(id, StatusBefore));
        var combinedAfter = siteIds.ToDictionary(id => id, id => links.Combined(id, StatusAfter));

        var open = await db.SlaIncidents
            .Where(i => i.TenantId == tenantId && i.State == SlaIncidentState.Open
                        && (siteIds.Contains(i.SiteId) || deviceIds.Contains(i.DeviceId)))
            .ToListAsync(ct);

        SlaSettings? settings = null;
        async Task<SlaSettings> Settings() => settings ??= await SlaSettingsStore.GetOrCreateAsync(db, tenantId, now, ct);

        // Filial sem nenhum link no ar (todos os links monitorados Down, após o lote): vale para os equipamentos comuns.
        bool SiteWithoutLink(Guid siteId) => combinedAfter.GetValueOrDefault(siteId) == DeviceStatus.Down;

        // Nível do incidente. Link: Down = Crítico se Principal ou se nenhum outro link monitorado ficou no ar após o lote,
        // senão Alto (backup caiu com o principal no ar); Degraded = Atenção. Equipamento comum: regra de sempre.
        SlaLevel LevelOf(Device d, DeviceStatus status, bool isLink)
        {
            if (!isLink || status != DeviceStatus.Down) return SlaRules.LevelFor(isLink, d.IsCritical, status);
            var anotherLinkUp = links.LinksOf(d.SiteId)
                .Any(l => l.Id != d.Id && StatusAfter(l.Id) is DeviceStatus.Up or DeviceStatus.Degraded);
            return SlaRules.LinkLevel(d.LinkRole == LinkRole.Primary, anotherLinkUp);
        }

        void Close(SlaIncident inc)
        {
            // Carência da volta do link: o equipamento que só demorou a reconectar (até 2 min) não é incidente da TI.
            inc.State = inc.OpenedByLinkReturn && now - inc.StartedAt <= AbsorbWindow
                ? SlaIncidentState.Absorbed : SlaIncidentState.Resolved;
            inc.EndedAt = now;
            open.Remove(inc);
        }

        async Task Open(Device d, DeviceStatus status, bool isLink, bool byLinkReturn = false)
        {
            var s = await Settings();
            var level = LevelOf(d, status, isLink);
            var inc = new SlaIncident
            {
                TenantId = tenantId, DeviceId = d.Id, SiteId = d.SiteId, DeviceName = d.Name,
                Level = level, Cause = isLink ? SlaCause.Operadora : SlaCause.Ti,
                StartedAt = now, State = SlaIncidentState.Open,
                TargetMinutes = SlaRules.TargetFor(level, s.CriticalMinutes, s.HighMinutes, s.WarningMinutes),
                Calendar = s.ToCalendar().Serialize(), OpenedByLinkReturn = byLinkReturn,
            };
            if (isLink)
            {
                // Dados do link congelados na abertura (o relatório da operadora não muda se o cadastro mudar depois).
                inc.LinkProviderId = d.LinkProviderId;
                inc.CircuitId = d.CircuitId;
                inc.LinkRole = d.LinkRole;
            }
            db.SlaIncidents.Add(inc);
            open.Add(inc);
        }

        void Absorb(Guid siteId)
        {
            // Incidentes de link (de qualquer link da filial) nunca são absorvidos: são da operadora.
            foreach (var i in open.Where(i => i.SiteId == siteId && !links.IsLink(i.DeviceId) && i.StartedAt >= now - AbsorbWindow).ToList())
            {
                i.State = SlaIncidentState.Absorbed;
                i.EndedAt = now;
                open.Remove(i);
            }
        }

        async Task LinkReturned(Guid siteId)
        {
            // Equipamentos que continuam com problema depois da volta do link ganham incidente próprio.
            var devices = await db.Devices.Include(d => d.State)
                .Where(d => d.TenantId == tenantId && d.SiteId == siteId && d.Enabled)
                .ToListAsync(ct);
            foreach (var d in devices)
            {
                if (links.IsLink(d.Id)) continue; // cada link cuida do próprio incidente
                if (d.State?.Status is not (DeviceStatus.Down or DeviceStatus.Degraded)) continue;
                if (!scope.IsMonitored(d) || open.Any(i => i.DeviceId == d.Id)) continue;
                if (maintenance.Covers(d)) continue;
                await Open(d, d.State.Status, isLink: false, byLinkReturn: true);
            }
        }

        async Task Apply(SlaChange c)
        {
            var d = c.Device;
            var existing = open.FirstOrDefault(i => i.DeviceId == d.Id);
            switch (c.New)
            {
                case DeviceStatus.Up:
                    // Sem incidente aberto não faz nada (ex.: equipamento reativado não ressuscita incidente cancelado).
                    if (existing is not null) Close(existing);
                    break;

                case DeviceStatus.Down or DeviceStatus.Degraded:
                    if (existing is not null)
                    {
                        var level = LevelOf(d, c.New, c.IsGateway);
                        // Com a filial sem nenhum link, a piora do equipamento é efeito do link: não encurta o prazo da TI.
                        if (SlaRules.IsStricter(level, existing.Level) && (c.IsGateway || !SiteWithoutLink(d.SiteId)))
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
                        if (maintenance.Covers(d)) break; // manutenção programada: não conta no SLA
                        if (d.MayBeOff && !c.IsGateway) break; // pode ficar desligado (notebook): não abre incidente
                        if (!c.IsGateway && SiteWithoutLink(d.SiteId)) break; // o incidente do link já cobre
                        if (c.Old == DeviceStatus.Unknown) break; // primeira observação: problema pode ser anterior ao monitoramento
                        await Open(d, c.New, c.IsGateway);
                    }
                    break;

                // Unknown/Unreachable: não abre nem fecha (o incidente segue aberto).
            }
        }

        // 1) Links: cada um abre/escala/fecha o próprio incidente.
        foreach (var c in changes.Where(c => c.IsGateway)) await Apply(c);

        // 2) Filial: absorção e "volta do link" só na transição do combinado para/de Down (todos os links fora).
        foreach (var siteId in siteIds)
        {
            var before = combinedBefore[siteId];
            var afterSite = combinedAfter[siteId];
            if (before != DeviceStatus.Down && afterSite == DeviceStatus.Down)
                Absorb(siteId);
            // Volta de verdade: algum link monitorado do lote saiu de Down para Up/Degraded (não só ficou Unreachable).
            else if (before == DeviceStatus.Down && afterSite != DeviceStatus.Down
                     && changes.Any(c => c.IsGateway && linkIds.Contains(c.Device.Id) && c.Device.SiteId == siteId
                                         && c.Old == DeviceStatus.Down && c.New is DeviceStatus.Up or DeviceStatus.Degraded))
                await LinkReturned(siteId);
        }

        // 3) Demais equipamentos, já sabendo se a filial ficou sem link.
        foreach (var c in changes.Where(c => !c.IsGateway)) await Apply(c);
    }
}

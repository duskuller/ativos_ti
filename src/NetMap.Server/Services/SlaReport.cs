using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

public sealed record SlaReport(
    string TenantName, DateOnly From, DateOnly To, DateTimeOffset MeasuredSince, SlaTotals Totals,
    IReadOnlyList<SlaLevelRow> ByLevel, IReadOnlyList<SlaIncidentRow> Open, IReadOnlyList<SlaIncidentRow> Incidents,
    IReadOnlyList<SlaSiteRow> Sites, IReadOnlyList<SlaProviderRow> Providers, IReadOnlyList<SlaMonthRow> Months,
    double UnmonitoredHours, SlaTargetsDto Targets);

/// <summary>AvgResolutionMinutes = média do tempo de relógio (início → volta) dos incidentes resolvidos contados no período.</summary>
public sealed record SlaTotals(
    double? OnTimePercent, double? TiPercent, double? OperadoraPercent, int OnTime, int Late, int OpenCount, int OpenLate,
    double? AvgResolutionMinutes, double? AvailabilityPercent);

/// <summary>
/// DueAt é calculado na leitura (pausas por falta de monitoramento podem empurrar o vencimento).
/// LateMinutes = tempo de relógio depois do vencimento (fim − vencimento; aberto: agora − vencimento); null se no prazo.
/// TargetMinutes (só abertos) = prazo efetivo em minutos contados, do início ao vencimento (já com escalada, horário
/// comercial e pausas): uma volta do relógio do prazo. null nos encerrados e em servidores antigos.
/// </summary>
public sealed record SlaIncidentRow(
    long Id, string SiteName, string DeviceName, SlaLevel Level, SlaCause Cause, DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt, SlaOutcome Outcome, double CountedMinutes, double? RemainingMinutes, DateTimeOffset? DueAt,
    double? LateMinutes = null, double? TargetMinutes = null, string? Provider = null, string? CircuitId = null,
    LinkRole? LinkRole = null);

/// <summary>Quadro da TV: até N incidentes abertos (vencimento mais próximo primeiro) e os totais de todos os abertos.</summary>
public sealed record SlaOpenNow(IReadOnlyList<SlaIncidentRow> Items, int Total, int Late);

/// <summary>AllowedMinutes = queda permitida no período inteiro (sem o tempo sem monitoramento); restante = Allowed − Down.</summary>
public sealed record SlaSiteRow(
    Guid SiteId, string SiteName, string? Provider, double? AvailabilityPercent, double TargetPercent, double DownMinutes,
    double AllowedMinutes);

public sealed record SlaProviderRow(
    string Provider, int Sites, double? AvailabilityPercent, int Outages, double? AvgRepairMinutes, int Late,
    Guid? ProviderId = null, int Links = 0, string? SupportPhone = null, string? SupportEmail = null,
    string? ContractNumber = null, double? ContractRepairHours = null);

public sealed record SlaLevelRow(SlaLevel Level, int TargetMinutes, int OnTime, int Late);

/// <summary>Month = "yyyy-MM"; só meses desde o início da medição, no máximo 6.</summary>
public sealed record SlaMonthRow(string Month, double? OnTimePercent);

/// <summary>Metas vigentes (as atuais; cada incidente guarda o prazo da sua abertura). OnTimeTargetPercent = meta de % no prazo.</summary>
public sealed record SlaTargetsDto(
    int CriticalMinutes, int HighMinutes, int WarningMinutes, bool BusinessHoursOnly, string BusinessStart, string BusinessEnd,
    IReadOnlyList<int> BusinessDays, string TimeZoneId, double AvailabilityTargetPercent, double OnTimeTargetPercent = 90);

/// <summary>
/// Monta o relatório de SLA de um período (datas no fuso da empresa, "até" inclusivo).
/// Filtra sempre pela empresa recebida (funciona com ou sem o filtro global do AppDb).
/// Regras: cada incidente conta uma vez — no prazo no período da volta, fora do prazo no período do vencimento;
/// abertos no prazo só aparecem em <see cref="SlaReport.Open"/>; absorvidos nunca aparecem; cancelados (gravados por
/// <see cref="SlaCancellation"/>) só aparecem se já estavam atrasados quando foram cancelados (contam como fora do
/// prazo no período do vencimento); o tempo sem monitoramento (<see cref="MonitoringGap"/>) pausa os prazos e sai do
/// denominador da disponibilidade, que começa na primeira evidência de monitoramento da empresa.
/// </summary>
public sealed class SlaReportBuilder(AppDb db, ILogger<SlaReportBuilder>? log = null)
{
    public const int MaxMonths = 6;

    private sealed record Evaluated(SlaIncident Incident, SlaEvaluation Eval, DateTimeOffset Due);

    /// <summary>Operadora de um link no relatório: Key = "id:…" (cadastrada) ou "txt:…" (texto antigo da filial).</summary>
    private sealed record ProviderRef(string Key, string Name, LinkProvider? Registered)
    {
        public static ProviderRef Of(LinkProvider p) => new("id:" + p.Id, p.Name, p);
    }

    /// <summary>Nome da operadora congelada no incidente; null se não tem ou se ela foi excluída.</summary>
    private static string? ProviderNameOf(SlaIncident i, IReadOnlyDictionary<Guid, LinkProvider> byId) =>
        i.LinkProviderId is { } id ? byId.GetValueOrDefault(id)?.Name : null;

    public async Task<SlaReport> BuildAsync(Guid tenantId, DateOnly from, DateOnly to, DateTimeOffset now, CancellationToken ct)
    {
        now = now.ToUniversalTime(); // o Npgsql só aceita offset 0 em parâmetros timestamptz
        var settings = await SlaSettingsStore.GetOrCreateAsync(db, tenantId, now, ct);
        var tenantName = await db.Tenants.Where(t => t.Id == tenantId).Select(t => t.Name).FirstOrDefaultAsync(ct) ?? "";
        var tz = ResolveZone(settings.TimeZoneId, log);

        var periodStart = StartOfDay(from, tz);
        var periodEnd = StartOfDay(to.AddDays(1), tz);
        // Disponibilidade só até agora: o futuro não é tempo disponível.
        var availEnd = periodEnd < now ? periodEnd : now;
        if (availEnd < periodStart) availEnd = periodStart;

        // Meses do gráfico: até 6, terminando no mês de "até", só desde o mês do início da medição.
        var measuredLocal = TimeZoneInfo.ConvertTime(settings.MeasuredSince, tz);
        var firstMeasured = new DateOnly(measuredLocal.Year, measuredLocal.Month, 1);
        var lastMonth = new DateOnly(to.Year, to.Month, 1);
        var months = Enumerable.Range(0, MaxMonths).Select(i => lastMonth.AddMonths(i - (MaxMonths - 1)))
            .Where(m => m >= firstMeasured).ToList();
        var loadStart = months.Count > 0 && StartOfDay(months[0], tz) < periodStart ? StartOfDay(months[0], tz) : periodStart;
        var monthsEnd = StartOfDay(lastMonth.AddMonths(1), tz);
        var loadEnd = monthsEnd > periodEnd ? monthsEnd : periodEnd;

        // ---- Incidentes ----
        // Estado gravado é a verdade (o cancelamento é gravado por SlaCancellation, nunca decidido aqui).
        var candidates = await db.SlaIncidents.AsNoTracking()
            .Where(i => i.TenantId == tenantId
                        && (i.State == SlaIncidentState.Open
                            || ((i.State == SlaIncidentState.Resolved || i.State == SlaIncidentState.Canceled)
                                && i.StartedAt < loadEnd && i.EndedAt >= loadStart)))
            .ToListAsync(ct);

        // ---- Pausas (tempo sem monitoramento): só as que terminam depois do início mais antigo que importa ----
        var earliest = candidates.Count > 0 && candidates.Min(i => i.StartedAt) < loadStart ? candidates.Min(i => i.StartedAt) : loadStart;
        var gaps = await db.MonitoringGaps.AsNoTracking()
            .Where(g => g.TenantId == tenantId && (g.EndedAt == null || g.EndedAt > earliest)).ToListAsync(ct);
        var pauses = Merge(gaps.Select(g => new Interval(g.StartedAt, g.EndedAt ?? now)));
        var unmonitored = Overlap(periodStart, availEnd, pauses);

        var evaluated = new List<Evaluated>(candidates.Count);
        foreach (var i in candidates)
        {
            try
            {
                var facts = i.ToFacts();
                // Abertos são avaliados "agora"; resolvidos pelo fim gravado.
                if (i.State == SlaIncidentState.Open) facts = facts with { EndedAt = null };
                // Só as pausas que terminam depois do início interessam (evita varrer anos de intervalos).
                var p = pauses.Where(x => x.End > i.StartedAt).ToList();
                var due = SlaRules.DueAt(facts, p);
                var eval = SlaRules.Evaluate(facts, now, p, due);
                // Cancelado: só conta se já tinha vencido quando foi cancelado (fora do prazo, no período do vencimento).
                if (i.State == SlaIncidentState.Canceled && eval.Outcome != SlaOutcome.Late) continue;
                evaluated.Add(new Evaluated(i, eval, due));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                // Um incidente com dados inválidos (calendário corrompido, prazo inalcançável) não derruba o relatório.
                log?.LogWarning(e, "SLA: incidente {IncidentId} ignorado no relatório (dados inválidos)", i.Id);
            }
        }

        var counted = Counted(evaluated, periodStart, periodEnd);
        var open = evaluated.Where(e => e.Incident.State == SlaIncidentState.Open && e.Incident.StartedAt < periodEnd)
            .OrderBy(e => e.Due).ToList();

        // ---- Filiais e operadoras ----
        // Nada medido (agente nunca visto, período só no futuro ou todo sem monitoramento) = sem número, nunca 100%.
        var agentSeen = await db.Agents.AsNoTracking().AnyAsync(a => a.TenantId == tenantId && a.LastSeen != null, ct);
        // Antes da primeira evidência de monitoramento (primeiro estado/queda gravados) não há o que medir: o início da
        // disponibilidade é limitado a ela (o tempo antes não conta como "no ar"). Não usa MeasuredSince: a
        // disponibilidade é calculada mesmo antes da ativação do SLA. Filiais não guardam data de criação: vale a da empresa.
        var firstEvidence = await FirstMonitoringEvidenceAsync(tenantId, ct);
        var availStart = firstEvidence is { } fe && fe > periodStart ? fe : periodStart;
        double? Availability(TimeSpan per, TimeSpan down, TimeSpan unmon) =>
            !agentSeen || firstEvidence is null || per <= TimeSpan.Zero || per - unmon <= TimeSpan.Zero
                ? null : SlaRules.AvailabilityPercent(per, down, unmon);

        var sites = await db.Sites.AsNoTracking().Where(s => s.TenantId == tenantId).ToListAsync(ct);
        var siteNames = sites.ToDictionary(s => s.Id, s => s.Name);
        var links = await SiteLinks.LoadAsync(db, tenantId, null, await MonitoringScope.LoadAsync(db, tenantId, ct), ct);
        var registered = await db.LinkProviders.AsNoTracking().Where(p => p.TenantId == tenantId).ToListAsync(ct);
        var providerById = registered.ToDictionary(p => p.Id);
        var providerByName = registered.GroupBy(p => p.Name.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.CurrentCultureIgnoreCase);
        // Operadora do link: a cadastrada; sem cadastro, o texto antigo da filial (ligado à cadastrada de mesmo nome).
        ProviderRef? RefOf(Device link, Site site)
        {
            if (link.LinkProviderId is { } id && providerById.TryGetValue(id, out var p)) return ProviderRef.Of(p);
            var text = site.LinkProvider?.Trim();
            if (string.IsNullOrEmpty(text)) return null;
            return providerByName.TryGetValue(text, out var byName) ? ProviderRef.Of(byName)
                : new ProviderRef("txt:" + text.ToUpperInvariant(), text, null);
        }
        // Operadora de cada link (inclusive desativados): atribui incidentes antigos, gravados antes das operadoras.
        var refByDevice = new Dictionary<Guid, ProviderRef>();
        foreach (var s in sites)
            foreach (var l in links.AllLinksOf(s.Id))
                if (RefOf(l, s) is { } pr) refByDevice[l.Id] = pr;
        ProviderRef? IncidentRef(SlaIncident i) =>
            i.LinkProviderId is { } id
                ? (providerById.TryGetValue(id, out var p) ? ProviderRef.Of(p) : null) // operadora excluída: sem linha
                : refByDevice.GetValueOrDefault(i.DeviceId);

        // Só links MONITORADOS: um link desativado não tem quedas gravadas e pareceria sempre no ar (verde enganoso).
        var siteLinks = sites.Select(s => (Site: s, Links: links.LinksOf(s.Id))).Where(x => x.Links.Count > 0)
            .OrderBy(x => x.Site.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var linkIds = siteLinks.SelectMany(x => x.Links).Select(d => d.Id).ToList();
        var outages = await db.Outages.AsNoTracking()
            .Where(o => o.TenantId == tenantId && o.Status == DeviceStatus.Down && linkIds.Contains(o.DeviceId)
                        && o.StartedAt < availEnd && (o.EndedAt == null || o.EndedAt > periodStart))
            .ToListAsync(ct);
        var downByLink = outages.GroupBy(o => o.DeviceId)
            .ToDictionary(g => g.Key, g => Merge(g.Select(o => new Interval(o.StartedAt, o.EndedAt ?? now))));
        List<Interval> DownOf(Guid deviceId) => downByLink.GetValueOrDefault(deviceId) ?? [];

        // Período medido da disponibilidade: [availStart, availEnd). Pode ser ≤ 0 (monitoramento começou depois) → "—".
        var period = availEnd - availStart;
        var availUnmonitored = period > TimeSpan.Zero ? Overlap(availStart, availEnd, pauses) : TimeSpan.Zero;
        var allowedStart = availStart < periodEnd ? availStart : periodEnd;
        var fullPeriod = periodEnd - allowedStart;
        var fullUnmonitored = Overlap(allowedStart, periodEnd, pauses);
        // Queda dentro de um período sem monitoramento não conta (esse tempo já saiu do denominador).
        TimeSpan MeasuredDown(List<Interval> down) => period <= TimeSpan.Zero ? TimeSpan.Zero
            : Overlap(availStart, availEnd, down) - Overlap(availStart, availEnd, Intersect(down, pauses));

        var siteDown = new Dictionary<Guid, TimeSpan>();
        var siteRows = siteLinks.Select(x =>
        {
            // Filial fora = TODOS os links monitorados fora ao mesmo tempo (interseção das quedas).
            var allDown = x.Links.Skip(1).Aggregate(DownOf(x.Links[0].Id), (acc, l) => Intersect(acc, DownOf(l.Id)));
            var down = MeasuredDown(allDown);
            siteDown[x.Site.Id] = down;
            var names = x.Links.Select(l => RefOf(l, x.Site)?.Name).OfType<string>()
                .Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
            return new SlaSiteRow(x.Site.Id, x.Site.Name, names.Count > 0 ? string.Join(" + ", names) : null,
                Availability(period, down, availUnmonitored), settings.AvailabilityTargetPercent, Minutes(down),
                Minutes(SlaRules.AllowedDowntime(fullPeriod - fullUnmonitored, settings.AvailabilityTargetPercent)));
        }).ToList();

        var totalDown = siteDown.Values.Aggregate(TimeSpan.Zero, (a, b) => a + b);
        var availability = Availability(period * siteLinks.Count, totalDown, availUnmonitored * siteLinks.Count); // sem filiais com link: null

        // Operadoras: cada link conta separado (por link, não por filial). Aparecem as que têm link monitorado ou
        // incidente contado no período.
        var linkRows = siteLinks.SelectMany(x => x.Links.Select(l => (SiteId: x.Site.Id, Link: l, Ref: RefOf(l, x.Site))))
            .Where(r => r.Ref is not null).ToList();
        var operadora = counted.Where(e => e.Incident.Cause == SlaCause.Operadora)
            .Select(e => (Eval: e, Ref: IncidentRef(e.Incident))).Where(x => x.Ref is not null).ToList();
        var providerRefs = linkRows.Select(r => r.Ref!).Concat(operadora.Select(x => x.Ref!))
            .GroupBy(r => r.Key).Select(g => g.First());
        var providers = providerRefs.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(p =>
        {
            var mine = linkRows.Where(r => r.Ref!.Key == p.Key).ToList();
            var ids = mine.Select(r => r.Link.Id).ToHashSet();
            var down = mine.Aggregate(TimeSpan.Zero, (a, r) => a + MeasuredDown(DownOf(r.Link.Id)));
            var provOutages = outages.Where(o => ids.Contains(o.DeviceId)).ToList();
            var repaired = provOutages.Where(o => o.EndedAt != null).Select(o => (o.EndedAt!.Value - o.StartedAt).TotalMinutes).ToList();
            var contract = p.Registered?.ContractRepairHours;
            // Fora do prazo: com prazo de contrato preenchido, ele substitui o prazo do SLA (tempo corrido);
            // sem contrato, vale o prazo do SLA do nível.
            var late = operadora.Count(x => x.Ref!.Key == p.Key
                && (contract is { } h
                    ? (x.Eval.Incident.EndedAt ?? now) - x.Eval.Incident.StartedAt > TimeSpan.FromHours(h)
                    : IsLate(x.Eval)));
            return new SlaProviderRow(p.Name, mine.Select(r => r.SiteId).Distinct().Count(),
                Availability(period * ids.Count, down, availUnmonitored * ids.Count),
                provOutages.Count, repaired.Count > 0 ? Math.Round(repaired.Average(), 1) : null, late,
                p.Registered?.Id, ids.Count, p.Registered?.SupportPhone, p.Registered?.SupportEmail,
                p.Registered?.ContractNumber, contract);
        }).ToList();

        // ---- Totais ----
        int OnTime(IEnumerable<Evaluated> l) => l.Count(e => e.Eval.Outcome == SlaOutcome.OnTime);
        int Late(IEnumerable<Evaluated> l) => l.Count(IsLate);
        double? Pct(IEnumerable<Evaluated> l) { var x = l.ToList(); return SlaRules.OnTimePercent(OnTime(x), Late(x)); }

        var resolved = counted.Where(e => e.Incident.EndedAt != null && e.Incident.State == SlaIncidentState.Resolved)
            .Select(e => (e.Incident.EndedAt!.Value - e.Incident.StartedAt).TotalMinutes).ToList();
        var totals = new SlaTotals(
            Pct(counted), Pct(counted.Where(e => e.Incident.Cause == SlaCause.Ti)),
            Pct(counted.Where(e => e.Incident.Cause == SlaCause.Operadora)),
            OnTime(counted), Late(counted), open.Count, open.Count(e => e.Eval.Outcome == SlaOutcome.OpenLate),
            resolved.Count > 0 ? Math.Round(resolved.Average(), 1) : null, availability);

        var byLevel = new[] { SlaLevel.Critical, SlaLevel.High, SlaLevel.Warning }.Select(l =>
        {
            var x = counted.Where(e => e.Incident.Level == l).ToList();
            return new SlaLevelRow(l, SlaRules.TargetFor(l, settings.CriticalMinutes, settings.HighMinutes, settings.WarningMinutes),
                OnTime(x), Late(x));
        }).ToList();

        var monthRows = months.Select(m => new SlaMonthRow(m.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
            Pct(Counted(evaluated, StartOfDay(m, tz), StartOfDay(m.AddMonths(1), tz))))).ToList();

        SlaIncidentRow Row(Evaluated e) => new(
            e.Incident.Id, siteNames.GetValueOrDefault(e.Incident.SiteId, "(removida)"), e.Incident.DeviceName,
            e.Incident.Level, e.Incident.Cause, e.Incident.StartedAt, e.Incident.EndedAt, e.Eval.Outcome,
            Minutes(e.Eval.Counted), e.Eval.Remaining is { } r ? Minutes(r) : null, e.Due.ToUniversalTime(),
            LateMinutes(e.Eval.Outcome, e.Incident.State == SlaIncidentState.Open ? null : e.Incident.EndedAt, e.Due, now),
            e.Incident.State == SlaIncidentState.Open ? OpenTargetMinutes(e.Incident, e.Eval, e.Due, pauses) : null,
            ProviderNameOf(e.Incident, providerById), e.Incident.CircuitId, e.Incident.LinkRole);

        var targets = new SlaTargetsDto(settings.CriticalMinutes, settings.HighMinutes, settings.WarningMinutes,
            settings.BusinessHoursOnly, settings.BusinessStart.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            settings.BusinessEnd.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            settings.BusinessDays, settings.TimeZoneId, settings.AvailabilityTargetPercent, settings.OnTimeTargetPercent);

        return new SlaReport(tenantName, from, to, settings.MeasuredSince, totals, byLevel,
            open.Select(Row).ToList(),
            counted.OrderBy(e => e.Eval.DecidedAt).ThenBy(e => e.Incident.Id).Select(Row).ToList(),
            siteRows, providers, monthRows, Math.Round(unmonitored.TotalHours, 1), targets);
    }

    /// <summary>
    /// Incidentes abertos agora, do vencimento mais próximo ao mais distante (quadro "SLA · prazos" da TV), no
    /// máximo <paramref name="max"/>, com o total de abertos e de vencidos. Mesmas regras do relatório (estado gravado,
    /// pausas por falta de monitoramento). Só leitura: não cria a configuração de SLA.
    /// </summary>
    public async Task<SlaOpenNow> OpenNowAsync(Guid tenantId, DateTimeOffset now, int max, CancellationToken ct = default)
    {
        now = now.ToUniversalTime();
        var open = await db.SlaIncidents.AsNoTracking()
            .Where(i => i.TenantId == tenantId && i.State == SlaIncidentState.Open).ToListAsync(ct);
        if (open.Count == 0) return new SlaOpenNow([], 0, 0);

        var earliest = open.Min(i => i.StartedAt);
        var gaps = await db.MonitoringGaps.AsNoTracking()
            .Where(g => g.TenantId == tenantId && (g.EndedAt == null || g.EndedAt > earliest)).ToListAsync(ct);
        var pauses = Merge(gaps.Select(g => new Interval(g.StartedAt, g.EndedAt ?? now)));

        var siteIds = open.Select(i => i.SiteId).Distinct().ToList();
        var siteNames = await db.Sites.AsNoTracking().Where(s => s.TenantId == tenantId && siteIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var providerIds = open.Where(i => i.LinkProviderId != null).Select(i => i.LinkProviderId!.Value).Distinct().ToList();
        var providers = providerIds.Count == 0 ? new Dictionary<Guid, LinkProvider>()
            : await db.LinkProviders.AsNoTracking().Where(p => p.TenantId == tenantId && providerIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, ct);

        var rows = new List<SlaIncidentRow>(open.Count);
        foreach (var i in open)
        {
            try
            {
                var facts = i.ToFacts() with { EndedAt = null };
                var p = pauses.Where(x => x.End > i.StartedAt).ToList();
                var due = SlaRules.DueAt(facts, p);
                var e = SlaRules.Evaluate(facts, now, p, due);
                rows.Add(new SlaIncidentRow(i.Id, siteNames.GetValueOrDefault(i.SiteId, "(removida)"), i.DeviceName, i.Level,
                    i.Cause, i.StartedAt, null, e.Outcome, Minutes(e.Counted), e.Remaining is { } r ? Minutes(r) : null,
                    due.ToUniversalTime(), LateMinutes(e.Outcome, null, due, now), OpenTargetMinutes(i, e, due, p),
                    ProviderNameOf(i, providers), i.CircuitId, i.LinkRole));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                log?.LogWarning(ex, "SLA: incidente {IncidentId} ignorado no quadro da TV (dados inválidos)", i.Id);
            }
        }
        return new SlaOpenNow(rows.OrderBy(r => r.DueAt).ThenBy(r => r.Id).Take(max).ToList(),
            rows.Count, rows.Count(r => r.Outcome == SlaOutcome.OpenLate));
    }

    /// <summary>
    /// Primeira evidência de que a empresa estava sendo monitorada: o mais antigo entre o início dos estados gravados
    /// e o início das quedas gravadas (agentes não guardam data de criação). Null = nada monitorado ainda.
    /// </summary>
    private async Task<DateTimeOffset?> FirstMonitoringEvidenceAsync(Guid tenantId, CancellationToken ct)
    {
        var state = await db.DeviceStates.AsNoTracking().Where(s => s.TenantId == tenantId)
            .MinAsync(s => (DateTimeOffset?)s.Since, ct);
        var outage = await db.Outages.AsNoTracking().Where(o => o.TenantId == tenantId)
            .MinAsync(o => (DateTimeOffset?)o.StartedAt, ct);
        if (state is null) return outage;
        if (outage is null) return state;
        return state < outage ? state : outage;
    }

    private static double? LateMinutes(SlaOutcome outcome, DateTimeOffset? end, DateTimeOffset due, DateTimeOffset now) =>
        outcome switch
        {
            SlaOutcome.Late => Minutes((end ?? now) - due),
            SlaOutcome.OpenLate => Minutes(now - due),
            _ => null,
        };

    /// <summary>Fuso do SLA; se o configurado não existir neste servidor, usa o padrão (com aviso no log).</summary>
    public static TimeZoneInfo ResolveZone(string? id, ILogger? log = null)
    {
        if (!string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) return tz;
        log?.LogWarning("SLA: fuso horário {TimeZoneId} não encontrado; usando {Default}", id, SlaCalendar.Default.TimeZoneId);
        return TimeZoneInfo.FindSystemTimeZoneById(SlaCalendar.Default.TimeZoneId);
    }

    private static bool IsLate(Evaluated e) => e.Eval.Outcome is SlaOutcome.Late or SlaOutcome.OpenLate;

    /// <summary>Incidentes que contam no intervalo [start, end): decididos (resolvidos no prazo ou vencidos) nele.</summary>
    private static List<Evaluated> Counted(IEnumerable<Evaluated> all, DateTimeOffset start, DateTimeOffset end) =>
        all.Where(e => e.Eval.Outcome is SlaOutcome.OnTime or SlaOutcome.Late or SlaOutcome.OpenLate
                       && e.Eval.DecidedAt is { } d && d >= start && d < end).ToList();

    /// <summary>Prazo efetivo de um aberto em minutos contados (início → vencimento): uma volta do relógio do prazo.</summary>
    private static double OpenTargetMinutes(SlaIncident i, SlaEvaluation e, DateTimeOffset due, IReadOnlyList<Interval> pauses) =>
        e.Remaining is { } r
            ? Minutes(e.Counted + r)
            : Minutes(SlaRules.Counted(i.StartedAt, due, SlaCalendar.Parse(i.Calendar), pauses));

    private static double Minutes(TimeSpan t) => Math.Round(t.TotalMinutes, 1, MidpointRounding.AwayFromZero);

    /// <summary>00:00 local do dia, no fuso da empresa.</summary>
    internal static DateTimeOffset StartOfDay(DateOnly day, TimeZoneInfo tz)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // Fusos que pulam a meia-noite (horário de verão): usa o primeiro instante válido.
        while (tz.IsInvalidTime(local)) local = local.AddMinutes(30);
        return new DateTimeOffset(local, tz.GetUtcOffset(local)).ToUniversalTime();
    }

    /// <summary>Une intervalos sobrepostos, ordenados.</summary>
    private static List<Interval> Merge(IEnumerable<Interval> items)
    {
        var result = new List<Interval>();
        foreach (var i in items.Where(i => i.End > i.Start).OrderBy(i => i.Start))
        {
            if (result.Count > 0 && i.Start <= result[^1].End)
            {
                if (i.End > result[^1].End) result[^1] = result[^1] with { End = i.End };
            }
            else result.Add(i);
        }
        return result;
    }

    /// <summary>Interseção de duas listas já unidas (ordenadas, sem sobreposição).</summary>
    private static List<Interval> Intersect(List<Interval> a, List<Interval> b)
    {
        var result = new List<Interval>();
        foreach (var x in a)
            foreach (var y in b)
            {
                var s = x.Start > y.Start ? x.Start : y.Start;
                var e = x.End < y.End ? x.End : y.End;
                if (e > s) result.Add(new Interval(s, e));
            }
        return Merge(result);
    }

    /// <summary>Tempo de uma lista unida que cai dentro de [start, end).</summary>
    private static TimeSpan Overlap(DateTimeOffset start, DateTimeOffset end, List<Interval> merged)
    {
        var total = TimeSpan.Zero;
        foreach (var i in merged)
        {
            var s = i.Start > start ? i.Start : start;
            var e = i.End < end ? i.End : end;
            if (e > s) total += e - s;
        }
        return total;
    }
}

using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>
/// Computador (desktop, notebook ou servidor cadastrado, ou máquina que envia o coletor sem cadastro).
/// LastOnlineAt = mais recente entre: respondendo ao agente agora/quando parou, última coleta e último sinal do acesso remoto.
/// LastLogon = mais recente entre o coletor (perfil usado por último) e o acesso remoto (usuário visto logado).
/// </summary>
public sealed record ComputerReportRow(
    Guid? DeviceId, string Name, string? SiteName, string? Sector, string? Ip, DeviceCategory? Category, bool Registered,
    DeviceStatus? Status, bool MayBeOff, string? OsLabel, string? OsBuild, bool OsUnsupported, DateTimeOffset? LastBootAt,
    int? DaysSinceBoot, int? Pending, int? Security, bool? RebootPending, DateTimeOffset? LastUpdateInstalledAt,
    string? LastLogonUser, DateTimeOffset? LastLogonAt, string? CurrentUser, DateTimeOffset? LastOnlineAt,
    int? DaysOffline, DateTimeOffset? CollectedAt, bool CollectorStale, bool RemoteInstalled, bool RemoteOnline,
    List<DiskInfo>? Disks = null, string? FullestDrive = null, double? FullestUsedPercent = null, double? FullestFreeGb = null,
    int DisksFull = 0, string? AntivirusName = null, List<string>? ProtectionIssues = null, bool? BitLockerOn = null,
    bool? FirewallEnabled = null, HardwareInfo? Hardware = null);

/// <summary>Equipamento no período. AvailabilityPercent null = não medido (pausado, pode ficar desligado ou sem dados).</summary>
public sealed record DeviceReportRow(
    Guid Id, string Name, string SiteName, string? Sector, string Ip, DeviceCategory Category, bool IsCritical, bool Enabled,
    bool MayBeOff, bool IsLink, DeviceStatus Status, DateTimeOffset? Since, DateTimeOffset? LastOnlineAt,
    double? AvailabilityPercent, int Outages, double DownMinutes, double LongestMinutes);

public sealed record LinkReportRow(
    Guid Id, string Name, string SiteName, string? Provider, LinkRole Role, string? CircuitId, int? BandwidthMbps, string Ip,
    bool Enabled, DeviceStatus Status, DateTimeOffset? Since, double? AvailabilityPercent, int Outages, double DownMinutes,
    double LongestMinutes, double? AvgRepairMinutes);

public sealed record OutageReportRow(
    long Id, Guid DeviceId, string DeviceName, string SiteName, DeviceCategory Category, bool IsLink, bool MayBeOff,
    DeviceStatus Status, string? Reason, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, double DurationMinutes);

/// <summary>
/// Equipamento de rede (switch, antena, roteador...): o que o SNMP informou por último (modelo, firmware, quando ligou)
/// e a comparação com a versão recomendada cadastrada. NoSnmpData = SNMP ligado mas sem leitura nas últimas 24 h.
/// </summary>
public sealed record NetworkReportRow(
    Guid Id, string Name, string SiteName, string? Sector, string Ip, DeviceCategory Category, bool Enabled, DeviceStatus Status,
    bool SnmpEnabled, string? Description, string? Model, string? Firmware, DateTimeOffset? BootAt, int? DaysSinceBoot,
    DateTimeOffset? SysInfoAt, bool NoSnmpData, string? Recommended, string? BaselineMatch, FirmwareCheck FirmwareCheck);

/// <summary>Relatório de um período (datas no fuso da empresa, "até" inclusivo). Truncated = lista cortada no limite.</summary>
public sealed record PeriodReport<T>(DateOnly From, DateOnly To, double UnmonitoredHours, IReadOnlyList<T> Rows, bool Truncated = false);

/// <summary>Monta os relatórios do menu Relatórios. Filtra sempre pela empresa recebida.</summary>
public sealed class ReportBuilder(AppDb db)
{
    public const int MaxOutageRows = 5000;
    private static readonly DeviceCategory[] ComputerCategories = [DeviceCategory.Desktop, DeviceCategory.Notebook, DeviceCategory.Server];

    /// <summary>Categorias da aba Rede (outros equipamentos entram se já mandaram leitura SNMP de sistema).</summary>
    public static readonly DeviceCategory[] NetworkCategories =
    [
        DeviceCategory.Link, DeviceCategory.Firewall, DeviceCategory.Switch, DeviceCategory.AccessPoint, DeviceCategory.Radio,
        DeviceCategory.Ups, DeviceCategory.Storage, DeviceCategory.Pbx, DeviceCategory.Recorder,
    ];
    public static readonly TimeSpan SysInfoStaleAfter = TimeSpan.FromHours(24);

    // ------------------------------------------------------------------ rede (firmware / reinicialização)

    public async Task<IReadOnlyList<NetworkReportRow>> NetworkAsync(Guid tenantId, DateTimeOffset now, CancellationToken ct)
    {
        now = now.ToUniversalTime();
        var devices = await db.Devices.AsNoTracking().Include(d => d.Site).Include(d => d.State)
            .Where(d => d.TenantId == tenantId && (NetworkCategories.Contains(d.Category)
                || (!ComputerCategories.Contains(d.Category) && d.State != null && d.State.SysInfoAt != null)))
            .ToListAsync(ct);
        var rules = (await db.FirmwareBaselines.AsNoTracking().Where(f => f.TenantId == tenantId).ToListAsync(ct))
            .Select(f => new FirmwareBaselineRule(f.Match, f.Recommended)).ToList();
        return devices.Select(d =>
        {
            var st = d.State;
            var rule = FirmwareRules.Find(rules, st?.SysModel, st?.SysDescription);
            int? days = st?.BootAt is { } b && b <= now ? (int)(now - b).TotalDays : null;
            var noData = d.SnmpEnabled && d.Enabled && (st?.SysInfoAt is not { } at || now - at > SysInfoStaleAfter);
            return new NetworkReportRow(d.Id, d.Name, d.Site?.Name ?? "", d.Sector, d.Ip, d.Category, d.Enabled,
                st?.Status ?? DeviceStatus.Unknown, d.SnmpEnabled, st?.SysDescription, st?.SysModel, st?.Firmware, st?.BootAt, days,
                st?.SysInfoAt, noData, rule?.Recommended, rule?.Match, FirmwareRules.Evaluate(st?.Firmware, rule));
        }).OrderBy(r => r.SiteName, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ------------------------------------------------------------------ computadores

    public async Task<IReadOnlyList<ComputerReportRow>> ComputersAsync(Guid tenantId, DateTimeOffset now, CancellationToken ct)
    {
        now = now.ToUniversalTime();
        var devices = await db.Devices.AsNoTracking().Include(d => d.Site).Include(d => d.State)
            .Where(d => d.TenantId == tenantId && ComputerCategories.Contains(d.Category)).ToListAsync(ct);
        var inventories = await db.MachineInventories.AsNoTracking().Where(m => m.TenantId == tenantId).ToListAsync(ct);
        var nodes = await db.RemoteNodes.AsNoTracking().Where(n => n.TenantId == tenantId && n.DeviceId != null).ToListAsync(ct);

        var invByDevice = inventories.Where(m => m.DeviceId != null).GroupBy(m => m.DeviceId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.CollectedAt).First());
        var nodeByDevice = nodes.GroupBy(n => n.DeviceId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(n => n.Online).ThenByDescending(n => n.LastSeenAt).First());

        var rows = new List<ComputerReportRow>(devices.Count);
        foreach (var d in devices)
            rows.Add(Row(d, invByDevice.GetValueOrDefault(d.Id), nodeByDevice.GetValueOrDefault(d.Id), now));
        // Máquinas que enviam o coletor mas não casam com nenhum equipamento (ou casam com outra categoria): aparecem
        // sem cadastro, para não sumirem do relatório.
        var shown = devices.Select(d => d.Id).ToHashSet();
        foreach (var m in inventories.Where(m => m.DeviceId is null || !shown.Contains(m.DeviceId.Value)))
            rows.Add(Row(null, m, null, now));
        return rows.OrderBy(r => r.SiteName ?? "￿", StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static ComputerReportRow Row(Device? d, MachineInventory? m, RemoteNode? n, DateTimeOffset now)
    {
        var detail = m is null ? null : InventoryService.ReadDetail(m);
        var boot = detail?.Os?.LastBootAt;
        var fromCollector = detail?.LastLogon is { User: { } u, At: { } at } ? new ReportRules.Logon(u, at) : null;
        var fromRemote = n is { LastLoggedUser: { } ru, LastLoggedAt: { } rat } ? new ReportRules.Logon(ru, rat) : null;
        var logon = ReportRules.Latest(fromCollector, fromRemote);
        var current = n is { Online: true, LoggedUser: { Length: > 0 } lu } ? lu : detail?.LastLogon?.CurrentUser;
        var lastOnline = ReportRules.LastOnline(d?.State?.Status, d?.State?.Since, now, m?.CollectedAt, n?.LastSeenAt,
            n is { Online: true } ? now : null);
        var answering = d?.State?.Status is DeviceStatus.Up or DeviceStatus.Degraded || n?.Online == true;
        var fullest = MachineHealth.Fullest(detail?.Disks);
        return new ComputerReportRow(
            d?.Id, d?.Name ?? m!.Hostname, d?.Site?.Name, d?.Sector, d?.Ip ?? m?.Ips.FirstOrDefault(), d?.Category, d is not null,
            d?.State?.Status, d?.MayBeOff ?? false, m?.OsLabel, m?.OsBuild, ReportRules.OsUnsupported(m?.OsLabel), boot,
            ReportRules.DaysSince(boot, now), m?.PendingCount, m?.SecurityCount, m?.RebootPending,
            detail?.LastUpdateInstalledAt, logon?.User, logon?.At, current, lastOnline,
            answering ? 0 : ReportRules.DaysSince(lastOnline, now), m?.CollectedAt,
            m is not null && InventoryRules.IsStale(m.CollectedAt, now), n is not null, n?.Online == true,
            detail?.Disks, fullest?.Drive, fullest is null ? null : MachineHealth.UsedPercent(fullest), fullest?.FreeGb,
            detail?.Disks?.Count(MachineHealth.IsFull) ?? 0, detail?.Security?.AntivirusName,
            m is null ? null : MachineHealth.ProtectionIssues(detail?.Security, m.CollectedAt) is { Count: > 0 } issues ? issues : null,
            detail?.Security?.BitLockerOn, detail?.Security?.FirewallEnabled, detail?.Hardware);
    }

    // ------------------------------------------------------------------ período (equipamentos, links, ocorrências)

    private sealed record Period(DateOnly From, DateOnly To, DateTimeOffset Start, DateTimeOffset End, DateTimeOffset AvailEnd,
        DateTimeOffset AvailStart, bool Measurable, List<Interval> Pauses);

    private async Task<Period> PeriodAsync(Guid tenantId, DateOnly from, DateOnly to, DateTimeOffset now, CancellationToken ct)
    {
        var tzId = await db.SlaSettings.AsNoTracking().Where(s => s.TenantId == tenantId).Select(s => s.TimeZoneId).FirstOrDefaultAsync(ct);
        var tz = SlaReportBuilder.ResolveZone(tzId);
        var start = SlaReportBuilder.StartOfDay(from, tz);
        var end = SlaReportBuilder.StartOfDay(to.AddDays(1), tz);
        var availEnd = end < now ? end : now;
        if (availEnd < start) availEnd = start;
        var gaps = await db.MonitoringGaps.AsNoTracking()
            .Where(g => g.TenantId == tenantId && (g.EndedAt == null || g.EndedAt > start) && g.StartedAt < availEnd).ToListAsync(ct);
        var pauses = Intervals.Merge(gaps.Select(g => new Interval(g.StartedAt, g.EndedAt ?? now)));
        // Igual ao SLA: sem agente visto ou antes da primeira evidência de monitoramento não há o que medir.
        var agentSeen = await db.Agents.AsNoTracking().AnyAsync(a => a.TenantId == tenantId && a.LastSeen != null, ct);
        var stateMin = await db.DeviceStates.AsNoTracking().Where(s => s.TenantId == tenantId).MinAsync(s => (DateTimeOffset?)s.Since, ct);
        var outageMin = await db.Outages.AsNoTracking().Where(o => o.TenantId == tenantId).MinAsync(o => (DateTimeOffset?)o.StartedAt, ct);
        DateTimeOffset? first = stateMin is null ? outageMin : outageMin is null ? stateMin : stateMin < outageMin ? stateMin : outageMin;
        var availStart = first is { } f && f > start ? (f < availEnd ? f : availEnd) : start;
        return new Period(from, to, start, end, availEnd, availStart, agentSeen && first is not null, pauses);
    }

    private async Task<Dictionary<Guid, List<Outage>>> OutagesAsync(Guid tenantId, Period p, DateTimeOffset now, CancellationToken ct) =>
        (await db.Outages.AsNoTracking()
            .Where(o => o.TenantId == tenantId && o.Status == DeviceStatus.Down && o.StartedAt < p.AvailEnd
                        && (o.EndedAt == null || o.EndedAt > p.Start))
            .ToListAsync(ct))
        .GroupBy(o => o.DeviceId).ToDictionary(g => g.Key, g => g.ToList());

    private static IEnumerable<Interval> Spans(IEnumerable<Outage> list, DateTimeOffset now) =>
        list.Select(o => new Interval(o.StartedAt, o.EndedAt ?? now));

    private static double Minutes(TimeSpan t) => Math.Round(t.TotalMinutes, 1, MidpointRounding.AwayFromZero);

    private static double Hours(Period p) =>
        Math.Round(Intervals.Overlap(p.Start, p.AvailEnd, p.Pauses).TotalHours, 1);

    public async Task<PeriodReport<DeviceReportRow>> DevicesAsync(Guid tenantId, DateOnly from, DateOnly to, DateTimeOffset now, CancellationToken ct)
    {
        now = now.ToUniversalTime();
        var p = await PeriodAsync(tenantId, from, to, now, ct);
        var devices = await db.Devices.AsNoTracking().Include(d => d.Site).Include(d => d.State)
            .Where(d => d.TenantId == tenantId).ToListAsync(ct);
        var links = await SiteLinks.LoadAsync(db, tenantId, null, await MonitoringScope.LoadAsync(db, tenantId, ct), ct);
        var outages = await OutagesAsync(tenantId, p, now, ct);
        var rows = devices.Select(d =>
        {
            var isLink = links.IsLink(d.Id);
            // Pode ficar desligado (não link) e pausado: as quedas aparecem, mas sem número de disponibilidade.
            var measure = p.Measurable && d.Enabled && !(d.MayBeOff && !isLink);
            var s = ReportRules.Downtime(p.AvailStart, p.AvailEnd, Spans(outages.GetValueOrDefault(d.Id) ?? [], now), p.Pauses, measure);
            var status = d.State?.Status ?? DeviceStatus.Unknown;
            return new DeviceReportRow(d.Id, d.Name, d.Site?.Name ?? "", d.Sector, d.Ip, d.Category, d.IsCritical, d.Enabled,
                d.MayBeOff, isLink, status, d.State?.Since, ReportRules.LastOnline(d.State?.Status, d.State?.Since, now),
                s.AvailabilityPercent, s.Count, Minutes(s.Down), Minutes(s.Longest));
        }).OrderBy(r => r.SiteName, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new PeriodReport<DeviceReportRow>(from, to, Hours(p), rows);
    }

    public async Task<PeriodReport<LinkReportRow>> LinksAsync(Guid tenantId, DateOnly from, DateOnly to, DateTimeOffset now, CancellationToken ct)
    {
        now = now.ToUniversalTime();
        var p = await PeriodAsync(tenantId, from, to, now, ct);
        var sites = await db.Sites.AsNoTracking().Where(s => s.TenantId == tenantId).ToListAsync(ct);
        var links = await SiteLinks.LoadAsync(db, tenantId, null, await MonitoringScope.LoadAsync(db, tenantId, ct), ct);
        var states = await db.DeviceStates.AsNoTracking().Where(s => s.TenantId == tenantId).ToDictionaryAsync(s => s.DeviceId, ct);
        var outages = await OutagesAsync(tenantId, p, now, ct);
        var rows = new List<LinkReportRow>();
        foreach (var site in sites)
        {
            var monitored = links.LinksOf(site.Id).Select(l => l.Id).ToHashSet();
            foreach (var l in links.AllLinksOf(site.Id))
            {
                // Medido desde que virou link (quedas de antes não são da operadora).
                var start = Intervals.LinkStart(p.AvailStart, l.LinkSince);
                if (start > p.AvailEnd) start = p.AvailEnd;
                var mine = (outages.GetValueOrDefault(l.Id) ?? []).Where(o => !(l.LinkSince is { } ls && (o.EndedAt ?? now) <= ls)).ToList();
                var s = ReportRules.Downtime(start, p.AvailEnd, Spans(mine, now), p.Pauses, p.Measurable && monitored.Contains(l.Id));
                var repaired = mine.Where(o => o.EndedAt != null).Select(o => (o.EndedAt!.Value - o.StartedAt).TotalMinutes).ToList();
                var st = states.GetValueOrDefault(l.Id);
                rows.Add(new LinkReportRow(l.Id, l.Name, site.Name, links.ProviderName(l.Id) ?? NullIfEmpty(site.LinkProvider),
                    l.LinkRole, l.CircuitId, l.BandwidthMbps, l.Ip, monitored.Contains(l.Id), st?.Status ?? DeviceStatus.Unknown,
                    st?.Since, s.AvailabilityPercent, s.Count, Minutes(s.Down), Minutes(s.Longest),
                    repaired.Count > 0 ? Math.Round(repaired.Average(), 1) : null));
            }
        }
        return new PeriodReport<LinkReportRow>(from, to, Hours(p),
            rows.OrderBy(r => r.SiteName, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Role).ThenBy(r => r.Name).ToList());
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public async Task<PeriodReport<OutageReportRow>> OutagesAsync(Guid tenantId, DateOnly from, DateOnly to, DateTimeOffset now, CancellationToken ct)
    {
        now = now.ToUniversalTime();
        var p = await PeriodAsync(tenantId, from, to, now, ct);
        var list = await db.Outages.AsNoTracking()
            .Where(o => o.TenantId == tenantId && (o.Status == DeviceStatus.Down || o.Status == DeviceStatus.Degraded)
                        && o.StartedAt < p.End && (o.EndedAt == null || o.EndedAt > p.Start))
            .OrderByDescending(o => o.StartedAt).Take(MaxOutageRows + 1).ToListAsync(ct);
        var truncated = list.Count > MaxOutageRows;
        if (truncated) list.RemoveAt(list.Count - 1);
        var ids = list.Select(o => o.DeviceId).Distinct().ToList();
        var devices = await db.Devices.AsNoTracking().Include(d => d.Site).Where(d => d.TenantId == tenantId && ids.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, ct);
        var siteNames = await db.Sites.AsNoTracking().Where(s => s.TenantId == tenantId).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var links = await SiteLinks.LoadAsync(db, tenantId, null, await MonitoringScope.LoadAsync(db, tenantId, ct), ct);
        var rows = list.Select(o =>
        {
            var d = devices.GetValueOrDefault(o.DeviceId);
            return new OutageReportRow(o.Id, o.DeviceId, d?.Name ?? "(removido)", siteNames.GetValueOrDefault(o.SiteId, "(removida)"),
                d?.Category ?? DeviceCategory.Other, links.IsLink(o.DeviceId), d?.MayBeOff ?? false, o.Status, o.Reason,
                o.StartedAt, o.EndedAt, Minutes((o.EndedAt ?? now) - o.StartedAt));
        }).ToList();
        return new PeriodReport<OutageReportRow>(from, to, Hours(p), rows, truncated);
    }
}

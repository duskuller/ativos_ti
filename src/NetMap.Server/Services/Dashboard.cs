using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

public sealed record DashboardSnapshot(
    string TenantName,
    DateTimeOffset GeneratedAt,
    AgentHealth Agent,
    IReadOnlyList<SiteView> Sites,
    IReadOnlyList<CategoryView> Categories,
    IReadOnlyList<EventView> RecentEvents,
    Totals Totals);

public sealed record AgentHealth(bool AnyAgent, bool Online, DateTimeOffset? LastSeen);

public sealed record Totals(int Devices, int Up, int Problems, int Unreachable, int SitesLinkDown);

public sealed record SiteView(
    Guid Id, string Name, string? City, string? State, double? Lat, double? Lon, bool IsHq,
    SiteStatus Status, DeviceStatus? LinkStatus, double? LinkLatencyMs, double? LinkLossPercent,
    DateTimeOffset? LinkDownSince, int Total, int Up, int Problems, int Unreachable);

public sealed record CategoryView(
    DeviceCategory Category, string Label, int Total, int Up, int Problems, int Unreachable,
    IReadOnlyList<ProblemView> Items);

public sealed record ProblemView(
    Guid DeviceId, Guid SiteId, string SiteName, string? Sector, string DeviceName, string Ip,
    DeviceStatus Status, string? Reason, DateTimeOffset Since, bool IsCritical);

public sealed record EventView(
    DateTimeOffset At, string SiteName, string DeviceName, DeviceStatus Status, string? Reason, bool Ended,
    DateTimeOffset? EndedAt);

public sealed class DashboardBuilder(AppDb db, IConfiguration config)
{
    public static readonly TimeSpan AgentOfflineAfter = TimeSpan.FromSeconds(90);

    public async Task<DashboardSnapshot> BuildAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await db.Tenants.FirstAsync(t => t.Id == tenantId, ct);
        var sites = await db.Sites.AsNoTracking().Where(s => s.TenantId == tenantId).ToListAsync(ct);
        var devices = await db.Devices.AsNoTracking().Include(d => d.State)
            .Where(d => d.TenantId == tenantId && d.Enabled).ToListAsync(ct);
        var agents = await db.Agents.AsNoTracking().Where(a => a.TenantId == tenantId).ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var lastSeen = agents.Max(a => a.LastSeen);
        var agentOnline = lastSeen is not null && now - lastSeen < AgentOfflineAfter;
        var forceDemo = config.GetValue<bool>("Demo:Enabled");
        var agent = new AgentHealth(agents.Count > 0 || forceDemo, agentOnline || forceDemo, lastSeen);

        var siteById = sites.ToDictionary(s => s.Id);
        var deviceById = devices.ToDictionary(d => d.Id);

        DeviceStatus? GatewayStatus(Site s) =>
            s.GatewayDeviceId is { } g && deviceById.TryGetValue(g, out var gd)
                ? gd.State?.Status ?? DeviceStatus.Unknown
                : null;

        // Status efetivo de cada equipamento (cinza se o link da unidade caiu).
        var effective = new Dictionary<Guid, DeviceStatus>();
        foreach (var d in devices)
        {
            var raw = d.State?.Status ?? DeviceStatus.Unknown;
            // Se o monitoramento parou, nada é verde: tudo vira "desconhecido".
            if (!agent.Online) raw = DeviceStatus.Unknown;
            var site = siteById.GetValueOrDefault(d.SiteId);
            var gw = site is null || !agent.Online ? null : GatewayStatus(site);
            effective[d.Id] = SiteRules.Effective(raw, site?.GatewayDeviceId == d.Id, gw);
        }

        static bool IsProblem(DeviceStatus s) => s is DeviceStatus.Down or DeviceStatus.Degraded;

        var siteViews = sites.OrderByDescending(s => s.IsHeadquarters).ThenBy(s => s.Name).Select(s =>
        {
            var ds = devices.Where(d => d.SiteId == s.Id).ToList();
            var eff = ds.Select(d => effective[d.Id]).ToList();
            var gwDev = s.GatewayDeviceId is { } g ? deviceById.GetValueOrDefault(g) : null;
            var gwStatus = agent.Online ? GatewayStatus(s) : null;
            var status = agent.Online ? SiteRules.Site(gwStatus, eff) : SiteStatus.Unknown;
            return new SiteView(s.Id, s.Name, s.City, s.State, s.Latitude, s.Longitude, s.IsHeadquarters,
                status, gwStatus, gwDev?.State?.LatencyMs, gwDev?.State?.LossPercent,
                gwStatus == DeviceStatus.Down ? gwDev?.State?.Since : null,
                ds.Count, eff.Count(e => e == DeviceStatus.Up), eff.Count(IsProblem),
                eff.Count(e => e == DeviceStatus.Unreachable));
        }).ToList();

        var categories = devices.GroupBy(d => d.Category).OrderBy(g => g.Key).Select(g =>
        {
            var items = g.Where(d => IsProblem(effective[d.Id]))
                .Select(d =>
                {
                    var site = siteById.GetValueOrDefault(d.SiteId);
                    return new ProblemView(d.Id, d.SiteId, site?.Name ?? "?", d.Sector, d.Name, d.Ip,
                        effective[d.Id], DescribeReason(d), d.State?.Since ?? now, d.IsCritical);
                })
                .OrderByDescending(p => p.Status == DeviceStatus.Down)
                .ThenByDescending(p => p.IsCritical)
                .ThenBy(p => p.Since)
                .ToList();
            return new CategoryView(g.Key, CategoryInfo.Label(g.Key), g.Count(),
                g.Count(d => effective[d.Id] == DeviceStatus.Up), items.Count,
                g.Count(d => effective[d.Id] == DeviceStatus.Unreachable), items);
        }).ToList();

        var outages = await db.Outages.AsNoTracking().Where(o => o.TenantId == tenantId)
            .OrderByDescending(o => o.EndedAt ?? o.StartedAt).Take(15).ToListAsync(ct);
        var events = outages.Select(o =>
        {
            var d = deviceById.GetValueOrDefault(o.DeviceId);
            return new EventView(o.EndedAt ?? o.StartedAt, siteById.GetValueOrDefault(o.SiteId)?.Name ?? "?",
                d?.Name ?? "(removido)", o.Status, o.Reason, o.EndedAt is not null, o.EndedAt);
        }).ToList();

        var totals = new Totals(devices.Count,
            effective.Values.Count(e => e == DeviceStatus.Up),
            effective.Values.Count(IsProblem),
            effective.Values.Count(e => e == DeviceStatus.Unreachable),
            siteViews.Count(s => s.Status == SiteStatus.LinkDown));

        return new DashboardSnapshot(tenant.Name, now, agent, siteViews, categories, events, totals);
    }

    private static string? DescribeReason(Device d)
    {
        var st = d.State;
        if (st is null) return null;
        if (st.DetailsJson is null) return st.Reason;
        try
        {
            var det = JsonSerializer.Deserialize<DeviceDetails>(st.DetailsJson, JsonDefaults.Options);
            if (det?.PortDiagnosis is { } diag && st.Status == DeviceStatus.Down) return diag;
        }
        catch (JsonException) { }
        return st.Reason;
    }
}

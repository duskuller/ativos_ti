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
    Totals Totals,
    IReadOnlyList<GroupDef> Groups,
    IReadOnlyList<ServerView> Servers,
    IReadOnlyList<SlaIncidentRow>? Sla = null,
    int? SlaOpenTotal = null,
    int? SlaOpenLate = null,
    bool HasWifiMap = false);

/// <summary>Servidor em destaque na TV: estado, serviços e uso de recursos.</summary>
public sealed record ServerView(Guid DeviceId, string Name, string Ip, Guid SiteId, string SiteName, DeviceStatus Status,
    string? Reason, DateTimeOffset Since, bool IsCritical, IReadOnlyList<ServiceStatus> Services,
    IReadOnlyList<string> ConfiguredServices, ResourceUsage? Resources, ResourceLimits? Limits);

public sealed record AgentHealth(bool AnyAgent, bool Online, DateTimeOffset? LastSeen);

public sealed record Totals(int Devices, int Up, int Problems, int Unreachable, int SitesLinkDown);

public sealed record SiteView(
    Guid Id, string Name, string? City, string? State, double? Lat, double? Lon, bool IsHq,
    SiteStatus Status, DeviceStatus? LinkStatus, double? LinkLatencyMs, double? LinkLossPercent,
    DateTimeOffset? LinkDownSince, int Total, int Up, int Problems, int Unreachable,
    IReadOnlyList<SiteGroupView> Groups, IReadOnlyList<SiteItemView> Items,
    IReadOnlyList<SiteLinkView> Links, string? BackupNote, DateTimeOffset? MaintenanceUntil = null, SiteWifiView? Wifi = null);

/// <summary>Wi-Fi da filial (ExtremeCloud IQ): aparelhos conectados agora, antenas lidas e as que estão cheias.</summary>
public sealed record SiteWifiView(int Clients, int Aps, IReadOnlyList<string> FullAps);

/// <summary>Link (porta de entrada) monitorado da filial, com o status de cada um.</summary>
/// <summary>Link da filial. Tráfego (Mb/s e % da velocidade contratada) só com medição recente; <c>TrafficFull</c> = aviso
/// "link quase cheio" ativo.</summary>
public sealed record SiteLinkView(Guid DeviceId, string Name, string? Provider, LinkRole Role, DeviceStatus Status,
    int? BandwidthMbps = null, double? InMbps = null, double? OutMbps = null, int? InPercent = null, int? OutPercent = null,
    bool TrafficFull = false);

/// <summary>Uma subcategoria dentro da filial (ex.: Impressoras 1/2).</summary>
public sealed record SiteGroupView(string Key, int Total, int Up, int Problems, int Unreachable, DeviceStatus Status);

/// <summary>Equipamento da filial com problema.</summary>
public sealed record SiteItemView(Guid DeviceId, string Name, string? Sector, string Ip, string GroupKey,
    DeviceStatus Status, string? Reason, DateTimeOffset Since, bool IsCritical, bool IsGateway, DateTimeOffset? MaintenanceUntil = null);

public sealed record CategoryView(
    DeviceCategory Category, string Key, string Label, string Icon, int Total, int Up, int Problems, int Unreachable,
    IReadOnlyList<ProblemView> Items);

public sealed record ProblemView(
    Guid DeviceId, Guid SiteId, string SiteName, string? Sector, string DeviceName, string Ip,
    DeviceStatus Status, string? Reason, DateTimeOffset Since, bool IsCritical, DateTimeOffset? MaintenanceUntil = null);

public sealed record EventView(
    DateTimeOffset At, string SiteName, string DeviceName, DeviceStatus Status, string? Reason, bool Ended,
    DateTimeOffset? EndedAt);

public sealed class DashboardBuilder(AppDb db, IConfiguration config)
{
    public static readonly TimeSpan AgentOfflineAfter = TimeSpan.FromSeconds(90);
    /// <summary>Máximo de incidentes no quadro de SLA da TV.</summary>
    public const int SlaTvMax = 5;

    public async Task<DashboardSnapshot> BuildAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await db.Tenants.FirstAsync(t => t.Id == tenantId, ct);
        var sites = await db.Sites.AsNoTracking().Where(s => s.TenantId == tenantId).ToListAsync(ct);
        var scope = await MonitoringScope.LoadAsync(db, tenantId, ct);
        var devices = (await db.Devices.AsNoTracking().Include(d => d.State).Include(d => d.Services).Include(d => d.LinkProvider)
            .Where(d => d.TenantId == tenantId && d.Enabled).ToListAsync(ct)).Where(scope.IsMonitored).ToList();
        var defs = scope.Definitions();
        var defByKey = defs.ToDictionary(d => d.Key);
        var agents = await db.Agents.AsNoTracking().Where(a => a.TenantId == tenantId).ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var maintenance = await MaintenanceScope.LoadAsync(db, tenantId, now, ct);
        var lastSeen = agents.Max(a => a.LastSeen);
        var agentOnline = lastSeen is not null && now - lastSeen < AgentOfflineAfter;
        var forceDemo = config.GetValue<bool>("Demo:Enabled");
        var agent = new AgentHealth(agents.Count > 0 || forceDemo, agentOnline || forceDemo, lastSeen);

        var siteById = sites.ToDictionary(s => s.Id);
        var deviceById = devices.ToDictionary(d => d.Id);

        // Links (portas de entrada) monitorados de cada filial; `devices` já contém só os monitorados.
        var links = new SiteLinks(devices.Where(d => d.IsLink), scope.IsMonitored);
        DeviceStatus? GatewayStatus(Site s) =>
            links.Combined(s.Id, id => deviceById.TryGetValue(id, out var ld) ? ld.State?.Status ?? DeviceStatus.Unknown : null);

        // Status efetivo de cada equipamento (cinza se o link da unidade caiu).
        var effective = new Dictionary<Guid, DeviceStatus>();
        foreach (var d in devices)
        {
            var raw = d.State?.Status ?? DeviceStatus.Unknown;
            // Se o monitoramento parou, nada é verde: tudo vira "desconhecido".
            if (!agent.Online) raw = DeviceStatus.Unknown;
            var site = siteById.GetValueOrDefault(d.SiteId);
            var gw = site is null || !agent.Online ? null : GatewayStatus(site);
            effective[d.Id] = SiteRules.Effective(raw, links.IsLink(d.Id), gw);
            // "Pode ficar desligado" (notebook): fora = desligado, cinza (sem dados), não é problema.
            if (d.MayBeOff && !links.IsLink(d.Id) && effective[d.Id] == DeviceStatus.Down) effective[d.Id] = DeviceStatus.Unknown;
        }

        static bool IsProblem(DeviceStatus s) => s is DeviceStatus.Down or DeviceStatus.Degraded;

        var siteViews = sites.OrderByDescending(s => s.IsHeadquarters).ThenBy(s => s.Name).Select(s =>
        {
            var ds = devices.Where(d => d.SiteId == s.Id).ToList();
            var eff = ds.Select(d => effective[d.Id]).ToList();
            var siteLinks = links.LinksOf(s.Id);
            var gwStatus = agent.Online ? GatewayStatus(s) : null;
            // Status de cada link como exibido (monitoramento parado = desconhecido, nada verde).
            DeviceStatus LinkStatusOf(Device l) => agent.Online ? l.State?.Status ?? DeviceStatus.Unknown : DeviceStatus.Unknown;
            static bool IsOnAir(DeviceStatus st) => st is DeviceStatus.Up or DeviceStatus.Degraded;
            var onAir = siteLinks.Where(l => IsOnAir(LinkStatusOf(l))).ToList();
            // Latência/perda exibidas = do primeiro link no ar (principal primeiro); sem nenhum no ar, do primeiro link.
            var gwDev = onAir.FirstOrDefault() ?? siteLinks.FirstOrDefault();
            var linkViews = siteLinks.Select(l =>
            {
                var fresh = LinkTrafficRecorder.IsFresh(l.State, now) && IsOnAir(LinkStatusOf(l));
                double? tin = fresh ? l.State!.TrafficInMbps : null, tout = fresh ? l.State!.TrafficOutMbps : null;
                return new SiteLinkView(l.Id, l.Name, l.LinkProvider?.Name, l.LinkRole, LinkStatusOf(l), l.BandwidthMbps, tin, tout,
                    tin is { } a ? TrafficRules.Percent(a, l.BandwidthMbps) : null, tout is { } b ? TrafficRules.Percent(b, l.BandwidthMbps) : null,
                    fresh && l.State!.TrafficFull && !maintenance.Covers(l));
            }).ToList();
            // "Funcionando no backup": nenhum link principal no ar e algum backup no ar (operadora desse backup).
            // Backup fora com o principal no ar não tem nota (a filial fica Atenção e o backup aparece na lista).
            var backupOnAir = onAir.Any(l => l.LinkRole == LinkRole.Primary) ? null
                : onAir.FirstOrDefault(l => l.LinkRole == LinkRole.Backup);
            var backupNote = backupOnAir is not null && siteLinks.Any(l => LinkStatusOf(l) == DeviceStatus.Down)
                ? BackupNote(backupOnAir.LinkProvider?.Name) : null;
            var status = agent.Online ? SiteRules.Site(gwStatus, eff) : SiteStatus.Unknown;
            var groups = ds.GroupBy(d => scope.KeyOf(d))
                .OrderBy(g => defs.ToList().FindIndex(x => x.Key == g.Key))
                .Select(g =>
                {
                    var st = g.Select(d => effective[d.Id]).ToList();
                    var worst = st.Contains(DeviceStatus.Down) ? DeviceStatus.Down
                        : st.Contains(DeviceStatus.Degraded) ? DeviceStatus.Degraded
                        : st.Count > 0 && st.All(x => x == DeviceStatus.Unreachable) ? DeviceStatus.Unreachable
                        : st.Contains(DeviceStatus.Up) ? DeviceStatus.Up : DeviceStatus.Unknown;
                    return new SiteGroupView(g.Key, st.Count, st.Count(x => x == DeviceStatus.Up), st.Count(IsProblem),
                        st.Count(x => x == DeviceStatus.Unreachable), worst);
                }).ToList();
            var items = ds.Where(d => IsProblem(effective[d.Id]))
                .Select(d => new SiteItemView(d.Id, d.Name, d.Sector, d.Ip, scope.KeyOf(d), effective[d.Id], DescribeReason(d),
                    d.State?.Since ?? now, d.IsCritical, links.IsLink(d.Id), maintenance.DeviceUntil(d)))
                .OrderByDescending(i => i.IsGateway).ThenByDescending(i => i.Status == DeviceStatus.Down)
                .ThenByDescending(i => i.IsCritical).ThenBy(i => i.Since).ToList();
            return new SiteView(s.Id, s.Name, s.City, s.State, s.Latitude, s.Longitude, s.IsHeadquarters,
                status, gwStatus, gwDev?.State?.LatencyMs, gwDev?.State?.LossPercent,
                // Fora desde = quando caiu o último link (todos fora).
                gwStatus == DeviceStatus.Down ? siteLinks.Max(l => l.State?.Since) : null,
                ds.Count, eff.Count(e => e == DeviceStatus.Up), eff.Count(IsProblem),
                eff.Count(e => e == DeviceStatus.Unreachable), groups, items, linkViews, backupNote, maintenance.SiteUntil(s.Id),
                WifiOf(ds, now));
        }).ToList();

        var categories = devices.GroupBy(d => scope.KeyOf(d)).Where(g => defByKey.ContainsKey(g.Key))
            .OrderBy(g => defs.ToList().FindIndex(x => x.Key == g.Key)).Select(g =>
        {
            var items = g.Where(d => IsProblem(effective[d.Id]))
                .Select(d =>
                {
                    var site = siteById.GetValueOrDefault(d.SiteId);
                    return new ProblemView(d.Id, d.SiteId, site?.Name ?? "?", d.Sector, d.Name, d.Ip,
                        effective[d.Id], DescribeReason(d), d.State?.Since ?? now, d.IsCritical, maintenance.DeviceUntil(d));
                })
                .OrderByDescending(p => p.Status == DeviceStatus.Down)
                .ThenByDescending(p => p.IsCritical)
                .ThenBy(p => p.Since)
                .ToList();
            var def = defByKey[g.Key];
            var cat = def.Custom ? DeviceCategory.Other : Enum.Parse<DeviceCategory>(g.Key);
            return new CategoryView(cat, def.Key, def.Label, def.Icon, g.Count(),
                g.Count(d => effective[d.Id] == DeviceStatus.Up), items.Count,
                g.Count(d => effective[d.Id] == DeviceStatus.Unreachable), items);
        }).ToList();

        var outages = await db.Outages.AsNoTracking().Where(o => o.TenantId == tenantId)
            .OrderByDescending(o => o.EndedAt ?? o.StartedAt).Take(15).ToListAsync(ct);
        var events = outages.Select(o =>
        {
            var d = deviceById.GetValueOrDefault(o.DeviceId);
            return new EventView(o.StartedAt, siteById.GetValueOrDefault(o.SiteId)?.Name ?? "?",
                d?.Name ?? "(removido)", o.Status, o.Reason, o.EndedAt is not null, o.EndedAt);
        }).ToList();

        var totals = new Totals(devices.Count,
            effective.Values.Count(e => e == DeviceStatus.Up),
            effective.Values.Count(IsProblem),
            effective.Values.Count(e => e == DeviceStatus.Unreachable),
            siteViews.Count(s => s.Status == SiteStatus.LinkDown));

        // Servidores: tipo "Servidores" ou qualquer equipamento com serviços configurados.
        var servers = devices.Where(d => d.Category == DeviceCategory.Server || d.Services.Count > 0)
            .Select(d =>
            {
                var det = DetailsOf(d);
                return new ServerView(d.Id, d.Name, d.Ip, d.SiteId, siteById.GetValueOrDefault(d.SiteId)?.Name ?? "?", effective[d.Id],
                    DescribeReason(d), d.State?.Since ?? now, d.IsCritical, det?.Services ?? [],
                    d.Services.OrderBy(x => x.Order).Select(x => $"{x.Name} ({x.Port})").ToList(),
                    agent.Online ? det?.Resources : null,
                    d.MonitorResources ? new ResourceLimits(d.CpuLimit, d.MemoryLimit, d.DiskLimit) : null);
            })
            .OrderBy(v => v.Status switch { DeviceStatus.Down => 0, DeviceStatus.Degraded => 1, DeviceStatus.Unreachable => 2, DeviceStatus.Unknown => 3, _ => 4 })
            .ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        // Quadro "SLA · prazos" da TV: só quando a empresa ligou (sem configuração gravada = desligado; não cria a linha).
        var showSla = await db.SlaSettings.AsNoTracking().Where(s => s.TenantId == tenantId).Select(s => s.ShowOnTv).FirstOrDefaultAsync(ct);
        var sla = showSla ? await new SlaReportBuilder(db).OpenNowAsync(tenantId, now, SlaTvMax, ct) : null;

        // Lista limitada a 5; os totais (abertos e vencidos) são de todos, para o título do quadro não subestimar.
        // Visão "Wi-Fi" da TV só aparece quando alguma planta tem antena posicionada (FK garante que a planta existe).
        var hasWifiMap = devices.Any(d => d.FloorPlanId != null && d.PlanX != null && d.PlanY != null);
        return new DashboardSnapshot(tenant.Name, now, agent, siteViews, categories, events, totals, defs, servers,
            sla?.Items, sla?.Total, sla?.Late, hasWifiMap);
    }

    /// <summary>Wi-Fi da filial: só antenas com leitura recente do ExtremeCloud IQ; null se nenhuma.</summary>
    internal static SiteWifiView? WifiOf(IEnumerable<Device> devices, DateTimeOffset now)
    {
        var aps = devices.Where(d => d.State is { WifiClients: not null, WifiAt: { } at } && now - at <= WifiRules.FreshFor).ToList();
        if (aps.Count == 0) return null;
        var full = aps.Where(d => d.State!.WifiConnected != false &&
                WifiRules.Level(d.State.WifiClients!.Value, d.WifiWarnAbove, d.WifiFullAbove) == WifiLevel.Full)
            .OrderByDescending(d => d.State!.WifiClients).Select(d => d.Name).ToList();
        return new SiteWifiView(aps.Sum(d => d.State!.WifiConnected == false ? 0 : d.State!.WifiClients!.Value), aps.Count, full);
    }

    /// <summary>Texto do cartão da filial com um link fora e outro no ar.</summary>
    public static string BackupNote(string? provider) =>
        string.IsNullOrWhiteSpace(provider) ? "Funcionando no backup" : $"Funcionando no backup ({provider})";

    private static DeviceDetails? DetailsOf(Device d)
    {
        if (d.State?.DetailsJson is not { } json) return null;
        try { return JsonSerializer.Deserialize<DeviceDetails>(json, JsonDefaults.Options); }
        catch (JsonException) { return null; }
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

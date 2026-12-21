using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Server.Endpoints;

/// <summary>Painel, cadastro (unidades, equipamentos, canais, agentes), histórico e configurações.</summary>
public static class ManagementEndpoints
{
    /// <summary>Versão deste servidor (sem "+hash"), usada para avisar agentes desatualizados.</summary>
    public static readonly string ServerVersion = VersionRules.Of(typeof(ManagementEndpoints).Assembly);
    public sealed record SiteDto(Guid Id, string Name, string? City, string? State, string? Address, double? Latitude,
        double? Longitude, bool IsHeadquarters, Guid? GatewayDeviceId, int DeviceCount, string? LinkProvider);
    public sealed record SiteInput(string Name, string? City, string? State, string? Address, double? Latitude,
        double? Longitude, bool IsHeadquarters, Guid? GatewayDeviceId, string? LinkProvider = null);

    public sealed record DeviceDto(Guid Id, Guid SiteId, string SiteName, string Name, string? Sector, string Ip,
        DeviceCategory Category, CheckMethod Method, int? TcpPort, bool IsCritical, bool Enabled, bool SnmpEnabled,
        string? SnmpCommunity, int SnmpVersion, Guid? UplinkSwitchId, string? UplinkPort, bool IsGateway,
        DeviceStatus Status, string? Reason, DateTimeOffset? Since, double? LatencyMs, double? LossPercent, DeviceDetails? Details,
        Guid? GroupId, bool Monitored, Guid? LinkProviderId = null, LinkRole LinkRole = LinkRole.Primary,
        string? CircuitId = null, int? BandwidthMbps = null, bool MayBeOff = false,
        InventorySummary? Inventory = null, RemoteSummary? Remote = null, string? SerialNumber = null, DateOnly? WarrantyUntil = null,
        Guid? TrafficDeviceId = null, string? TrafficInterface = null);
    public sealed record DeviceInput(Guid SiteId, string Name, string? Sector, string Ip, DeviceCategory Category,
        CheckMethod Method, int? TcpPort, bool IsCritical, bool Enabled, bool SnmpEnabled, string? SnmpCommunity,
        int SnmpVersion, Guid? UplinkSwitchId, string? UplinkPort, bool IsGateway, Guid? GroupId = null,
        Guid? LinkProviderId = null, LinkRole LinkRole = LinkRole.Primary, string? CircuitId = null, int? BandwidthMbps = null,
        bool? MayBeOff = null, string? SerialNumber = null, string? WarrantyUntil = null,
        Guid? TrafficDeviceId = null, string? TrafficInterface = null);
    public sealed record ProviderDto(Guid Id, string Name, string? SupportPhone, string? SupportEmail, string? ContractNumber,
        double? ContractRepairHours, string? Notes, int LinkCount);
    public sealed record RenameInput(string Name);
    /// <summary>Mudar tipo em lote: informe <c>Category</c> (troca o tipo) OU <c>GroupId</c> (coloca no grupo da empresa).</summary>
    public sealed record DeviceTypeInput(List<Guid>? Ids, DeviceCategory? Category, Guid? GroupId);
    public sealed record CategoryToggleInput(bool Monitored);
    public sealed record CategoryLabelInput(string? Label);
    public sealed record GroupInput(string Name, string? Icon, bool Monitored = true);

    public sealed record ChannelDto(Guid Id, ChannelType Type, string Name, string Target, bool Enabled,
        IReadOnlyList<string> Levels, bool NotifyRecovery, bool HasSecret);
    /// <summary>Secret: token do bot do Telegram (só escrita; vazio mantém o atual).</summary>
    public sealed record ChannelInput(ChannelType Type, string Name, string Target, bool Enabled,
        IReadOnlyList<string>? Levels = null, bool NotifyRecovery = true, string? Secret = null);
    public sealed record AgentInput(string Name);
    public sealed record SettingsInput(string TenantName);
    public sealed record ZabbixPreviewInput(string Url, string Token);
    public sealed record ZabbixImportSite(string GroupId, string Name, double? Latitude, double? Longitude);
    public sealed record ZabbixImportDevice(string HostId, string GroupId, string Name, string Ip, DeviceCategory Category,
        string? Sector, bool SnmpEnabled, string? SnmpCommunity);
    public sealed record ZabbixImportInput(IReadOnlyList<ZabbixImportSite> Sites, IReadOnlyList<ZabbixImportDevice> Devices);

    private static Guid Tenant(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(Claims.Tenant)!);

    public static void MapManagement(this WebApplication app)
    {
        var read = app.MapGroup("/api").RequireAuthorization();
        var admin = app.MapGroup("/api").RequireAuthorization("admin");

        // ---------- Painel ----------
        read.MapGet("/dashboard", (ClaimsPrincipal u, DashboardBuilder b, CancellationToken ct) => b.BuildAsync(Tenant(u), ct));

        // ---------- Unidades ----------
        admin.MapGet("/sites", async (AppDb db, ClaimsPrincipal u) =>
        {
            var list = await db.Sites.AsNoTracking().OrderByDescending(s => s.IsHeadquarters).ThenBy(s => s.Name)
                .Select(s => new { s, Count = s.Devices.Count }).ToListAsync();
            var links = await LoadLinksAsync(db, Tenant(u), null);
            return list.Select(x => ToDto(x.s, x.Count, links));
        });

        admin.MapPost("/sites", async (SiteInput input, AppDb db, ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            if (Validate(input) is { } err) return err;
            var site = new Site { TenantId = Tenant(u) };
            await ApplyAsync(db, site, input);
            db.Sites.Add(site);
            await db.SaveChangesAsync();
            b.RequestUpdate(site.TenantId);
            return Results.Ok(ToDto(site, 0, await LoadLinksAsync(db, site.TenantId, [site.Id])));
        });

        admin.MapPut("/sites/{id:guid}", async (Guid id, SiteInput input, AppDb db, StatusBroadcaster b) =>
        {
            if (Validate(input) is { } err) return err;
            var site = await db.Sites.FirstOrDefaultAsync(s => s.Id == id);
            if (site is null) return Results.NotFound();
            await ApplyAsync(db, site, input);
            await db.SaveChangesAsync();
            b.RequestUpdate(site.TenantId);
            return Results.Ok(ToDto(site, await db.Devices.CountAsync(d => d.SiteId == id),
                await LoadLinksAsync(db, site.TenantId, [site.Id])));
        });

        admin.MapDelete("/sites/{id:guid}", async (Guid id, AppDb db, StatusBroadcaster b) =>
        {
            var site = await db.Sites.FirstOrDefaultAsync(s => s.Id == id);
            if (site is null) return Results.NotFound();
            var deviceIds = await db.Devices.Where(d => d.SiteId == id).Select(d => d.Id).ToListAsync();
            await db.Devices.Where(d => d.UplinkSwitchId != null && deviceIds.Contains(d.UplinkSwitchId.Value))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.UplinkSwitchId, (Guid?)null));
            db.Sites.Remove(site);
            await db.SaveChangesAsync();
            await SlaCancellation.CancelOrphansAsync(db, site.TenantId, DateTimeOffset.UtcNow); // equipamentos da filial saíram
            b.RequestUpdate(site.TenantId);
            return Results.NoContent();
        });

        // ---------- Equipamentos ----------
        admin.MapGet("/devices", async (Guid? siteId, AppDb db, ClaimsPrincipal u) =>
        {
            var q = db.Devices.AsNoTracking().Include(d => d.Site).Include(d => d.State).AsQueryable();
            if (siteId is not null) q = q.Where(d => d.SiteId == siteId);
            var list = await q.OrderBy(d => d.Site!.Name).ThenBy(d => d.Category).ThenBy(d => d.Name).ToListAsync();
            var scope = await MonitoringScope.LoadAsync(db, Tenant(u));
            // SO/atualizações (coletor nos PCs). Vincula antes as máquinas que acabaram de ganhar cadastro.
            await InventoryService.RelinkAsync(db, Tenant(u));
            var now = DateTimeOffset.UtcNow;
            var inv = (await db.MachineInventories.AsNoTracking().Where(m => m.DeviceId != null).ToListAsync())
                .GroupBy(m => m.DeviceId!.Value).ToDictionary(g => g.Key, g => InventoryService.Summary(g.MaxBy(m => m.CollectedAt)!, now));
            // Acesso remoto: só o que o sincronizador gravou (não chama o MeshCentral aqui).
            var remote = await RemoteService.SummariesAsync(db, Tenant(u), default);
            return list.Select(d => ToDto(d, scope) with { Inventory = inv.GetValueOrDefault(d.Id), Remote = remote.GetValueOrDefault(d.Id) });
        });

        admin.MapPost("/devices", async (DeviceInput input, AppDb db, ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            var device = new Device { TenantId = Tenant(u) };
            if (await ApplyAsync(db, device, input) is { } err) return err;
            db.Devices.Add(device);
            await db.SaveChangesAsync();
            b.RequestUpdate(device.TenantId);
            device.Site = await db.Sites.FirstAsync(s => s.Id == device.SiteId);
            return Results.Ok(ToDto(device));
        });

        admin.MapPut("/devices/{id:guid}", async (Guid id, DeviceInput input, AppDb db, StatusBroadcaster b) =>
        {
            var device = await db.Devices.Include(d => d.State).FirstOrDefaultAsync(d => d.Id == id);
            if (device is null) return Results.NotFound();
            if (await ApplyAsync(db, device, input) is { } err) return err;
            await db.SaveChangesAsync();
            await SlaCancellation.CancelOrphansAsync(db, device.TenantId, DateTimeOffset.UtcNow); // desativado / mudou de grupo
            b.RequestUpdate(device.TenantId);
            device.Site = await db.Sites.FirstAsync(s => s.Id == device.SiteId);
            return Results.Ok(ToDto(device));
        });

        admin.MapDelete("/devices/{id:guid}", async (Guid id, AppDb db, StatusBroadcaster b) =>
        {
            var device = await db.Devices.FirstOrDefaultAsync(d => d.Id == id);
            if (device is null) return Results.NotFound();
            await db.Devices.Where(d => d.UplinkSwitchId == id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.UplinkSwitchId, (Guid?)null));
            db.Devices.Remove(device);
            await db.SaveChangesAsync();
            await SlaCancellation.CancelOrphansAsync(db, device.TenantId, DateTimeOffset.UtcNow);
            b.RequestUpdate(device.TenantId);
            return Results.NoContent();
        });

        // Mudar o tipo (ou o grupo da empresa) de vários equipamentos de uma vez.
        admin.MapPost("/devices/type", async (DeviceTypeInput input, AppDb db, ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            var ids = (input.Ids ?? []).Distinct().ToList();
            if (ids.Count is 0 or > DeviceTypeChange.MaxDevices)
                return Problem($"Selecione de 1 a {DeviceTypeChange.MaxDevices} equipamentos.");
            if ((input.Category is null) == (input.GroupId is null)) return Problem("Escolha um tipo ou um grupo.");
            if (input.Category is { } c && !Enum.IsDefined(c)) return Problem("Tipo inválido.");
            if (input.GroupId is { } gid && !await db.DeviceGroups.AnyAsync(g => g.Id == gid)) return Problem("Grupo não encontrado.");

            var devices = await db.Devices.Where(d => ids.Contains(d.Id)).ToListAsync(); // filtro da empresa vale aqui
            var noLongerSwitches = devices.Where(d => DeviceTypeChange.Apply(d, input.Category, input.GroupId)).Select(d => d.Id).ToList();
            if (noLongerSwitches.Count > 0)
                await db.Devices.Where(d => d.UplinkSwitchId != null && noLongerSwitches.Contains(d.UplinkSwitchId.Value))
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.UplinkSwitchId, (Guid?)null));
            await db.SaveChangesAsync();
            await SlaCancellation.CancelOrphansAsync(db, Tenant(u), DateTimeOffset.UtcNow); // tipo/grupo desligado no "O que monitorar"
            b.RequestUpdate(Tenant(u));
            return Results.Ok(new { updated = devices.Count });
        });

        // ---------- Renomear filial ----------
        admin.MapPatch("/sites/{id:guid}/name", async (Guid id, RenameInput input, AppDb db, StatusBroadcaster b) =>
        {
            var site = await db.Sites.FirstOrDefaultAsync(s => s.Id == id);
            if (site is null) return Results.NotFound();
            var others = await db.Sites.Where(s => s.Id != id).Select(s => s.Name).ToListAsync();
            if (SiteNames.Validate(input.Name, others) is { } err) return Problem(err);
            site.Name = SiteNames.Clean(input.Name);
            await db.SaveChangesAsync();
            b.RequestUpdate(site.TenantId);
            return Results.Ok(new { site.Id, site.Name });
        });

        // ---------- O que monitorar (tipos padrão + grupos da empresa) ----------
        admin.MapGet("/groups", async (AppDb db, ClaimsPrincipal u) =>
        {
            var tenantId = Tenant(u);
            var scope = await MonitoringScope.LoadAsync(db, tenantId);
            var counts = await db.Devices.Where(d => d.GroupId == null).GroupBy(d => d.Category)
                .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var groupCounts = await db.Devices.Where(d => d.GroupId != null).GroupBy(d => d.GroupId!.Value)
                .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var groups = await db.DeviceGroups.AsNoTracking().OrderBy(g => g.Name).ToListAsync();
            return Results.Ok(new
            {
                categories = CategoryInfo.DisplayOrder.Select(c => new
                {
                    category = c, label = scope.Label(c), defaultLabel = CategoryInfo.Label(c), icon = CategoryInfo.Icon(c),
                    monitored = scope.IsCategoryMonitored(c), deviceCount = counts.GetValueOrDefault(c),
                }),
                custom = groups.Select(g => new { g.Id, g.Name, g.Icon, g.Monitored, deviceCount = groupCounts.GetValueOrDefault(g.Id) }),
                icons = CategoryInfo.GroupIcons,
            });
        });

        admin.MapPut("/groups/categories/{category}", async (DeviceCategory category, CategoryToggleInput input, AppDb db,
            ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            var t = await db.Tenants.FirstAsync(x => x.Id == Tenant(u));
            var set = t.DisabledCategories.ToHashSet();
            if (input.Monitored) set.Remove(category.ToString()); else set.Add(category.ToString());
            t.DisabledCategories = set.OrderBy(x => x).ToArray();
            await db.SaveChangesAsync();
            await SlaCancellation.CancelOrphansAsync(db, t.Id, DateTimeOffset.UtcNow);
            b.RequestUpdate(t.Id);
            return Results.NoContent();
        });

        // Renomear um tipo padrão (vazio ou o nome padrão = volta ao padrão).
        admin.MapPut("/groups/categories/{category}/label", async (DeviceCategory category, CategoryLabelInput input, AppDb db,
            ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            var tenantId = Tenant(u);
            var scope = await MonitoringScope.LoadAsync(db, tenantId);
            var others = CategoryInfo.DisplayOrder.Where(c => c != category).Select(scope.Label)
                .Concat(await db.DeviceGroups.Select(g => g.Name).ToListAsync());
            var (label, err) = CategoryLabels.Normalize(category, input.Label, others);
            if (err is not null) return Problem(err);
            var row = await db.CategoryLabels.FirstOrDefaultAsync(x => x.Category == category);
            if (label is null) { if (row is not null) db.CategoryLabels.Remove(row); }
            else if (row is null) db.CategoryLabels.Add(new CategoryLabel { TenantId = tenantId, Category = category, Label = label });
            else row.Label = label;
            await db.SaveChangesAsync();
            b.RequestUpdate(tenantId);
            return Results.Ok(new { category, label = label ?? CategoryInfo.Label(category), defaultLabel = CategoryInfo.Label(category) });
        });

        admin.MapPost("/groups", async (GroupInput input, AppDb db, ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            var tenantId = Tenant(u);
            var existing = await db.DeviceGroups.Select(g => g.Name).ToListAsync();
            if (GroupNames.Validate(input.Name, existing) is { } err) return Problem(err);
            var g = new DeviceGroup
            {
                TenantId = tenantId, Name = SiteNames.Clean(input.Name), Monitored = input.Monitored,
                Icon = CategoryInfo.GroupIcons.Contains(input.Icon) ? input.Icon! : "box",
            };
            db.DeviceGroups.Add(g);
            await db.SaveChangesAsync();
            b.RequestUpdate(tenantId);
            return Results.Ok(new { g.Id, g.Name, g.Icon, g.Monitored, deviceCount = 0 });
        });

        admin.MapPut("/groups/{id:guid}", async (Guid id, GroupInput input, AppDb db, StatusBroadcaster b) =>
        {
            var g = await db.DeviceGroups.FirstOrDefaultAsync(x => x.Id == id);
            if (g is null) return Results.NotFound();
            var existing = await db.DeviceGroups.Where(x => x.Id != id).Select(x => x.Name).ToListAsync();
            if (GroupNames.Validate(input.Name, existing) is { } err) return Problem(err);
            g.Name = SiteNames.Clean(input.Name);
            g.Icon = CategoryInfo.GroupIcons.Contains(input.Icon) ? input.Icon! : g.Icon;
            g.Monitored = input.Monitored;
            await db.SaveChangesAsync();
            await SlaCancellation.CancelOrphansAsync(db, g.TenantId, DateTimeOffset.UtcNow);
            b.RequestUpdate(g.TenantId);
            return Results.Ok(new { g.Id, g.Name, g.Icon, g.Monitored });
        });

        admin.MapDelete("/groups/{id:guid}", async (Guid id, AppDb db, ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            // Os equipamentos do grupo continuam cadastrados e voltam para o tipo original deles.
            await db.Devices.Where(d => d.GroupId == id).ExecuteUpdateAsync(x => x.SetProperty(d => d.GroupId, (Guid?)null));
            var n = await db.DeviceGroups.Where(g => g.Id == id).ExecuteDeleteAsync();
            await SlaCancellation.CancelOrphansAsync(db, Tenant(u), DateTimeOffset.UtcNow); // voltaram ao tipo (pode estar desligado)
            b.RequestUpdate(Tenant(u));
            return n == 0 ? Results.NotFound() : Results.NoContent();
        });

        // ---------- Operadoras de link ----------
        admin.MapGet("/providers", async (AppDb db) =>
        {
            var counts = await db.Devices.Where(d => d.IsLink && d.LinkProviderId != null)
                .GroupBy(d => d.LinkProviderId!.Value).Select(g => new { Id = g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.N);
            var list = await db.LinkProviders.AsNoTracking().OrderBy(p => p.Name).ToListAsync();
            return list.Select(p => ToDto(p, counts.GetValueOrDefault(p.Id))).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase);
        });

        admin.MapPost("/providers", (ProviderInput input, AppDb db, ClaimsPrincipal u) => CreateProviderAsync(db, Tenant(u), input));

        admin.MapPut("/providers/{id:guid}", (Guid id, ProviderInput input, AppDb db) => UpdateProviderAsync(db, id, input));

        admin.MapDelete("/providers/{id:guid}", async (Guid id, AppDb db) =>
            await ProviderRules.DeleteAsync(db, id) == 0 ? Results.NotFound() : Results.NoContent());

        // ---------- Canais de aviso ----------
        admin.MapGet("/channels", async (AppDb db) =>
            (await db.Channels.AsNoTracking().OrderBy(c => c.Name).ToListAsync()).Select(ToDto));

        admin.MapPost("/channels", async (ChannelInput input, AppDb db, ClaimsPrincipal u, IOptions<SecurityOptions> sec, SecretBox secrets) =>
        {
            if (Validate(input, sec.Value, isNew: true) is { } err) return err;
            var ch = new NotificationChannel { TenantId = Tenant(u), Type = input.Type, Name = input.Name.Trim(), Target = input.Target.Trim(), Enabled = input.Enabled };
            ApplyChannelOptions(ch, input, secrets);
            db.Channels.Add(ch);
            await db.SaveChangesAsync();
            return Results.Ok(ToDto(ch));
        });

        admin.MapPut("/channels/{id:guid}", async (Guid id, ChannelInput input, AppDb db, IOptions<SecurityOptions> sec, SecretBox secrets) =>
        {
            var ch = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
            if (ch is null) return Results.NotFound();
            if (Validate(input, sec.Value, isNew: ch.Type != input.Type || ch.SecretProtected is null) is { } err) return err;
            (ch.Type, ch.Name, ch.Target, ch.Enabled) = (input.Type, input.Name.Trim(), input.Target.Trim(), input.Enabled);
            ApplyChannelOptions(ch, input, secrets);
            await db.SaveChangesAsync();
            return Results.Ok(ToDto(ch));
        });

        admin.MapDelete("/channels/{id:guid}", async (Guid id, AppDb db) =>
        {
            var n = await db.Channels.Where(c => c.Id == id).ExecuteDeleteAsync();
            return n == 0 ? Results.NotFound() : Results.NoContent();
        });

        admin.MapPost("/channels/{id:guid}/test", async (Guid id, AppDb db, IEnumerable<INotificationSender> senders, CancellationToken ct) =>
        {
            var ch = await db.Channels.FirstOrDefaultAsync(c => c.Id == id, ct);
            if (ch is null) return Results.NotFound();
            var sender = senders.First(s => s.Type == ch.Type);
            var evt = new NotifyEvent(ch.TenantId, NotifyKind.LinkUp, "Teste", "Teste de aviso do Ativos TI",
                "Se você está lendo isto, os avisos deste canal estão funcionando.", DateTimeOffset.UtcNow);
            try
            {
                await sender.SendAsync(ch, new OutgoingMessage("✅ Teste de aviso do Ativos TI", [evt]), ct);
                return Results.Ok(new { ok = true, error = (string?)null });
            }
            catch (Exception ex)
            {
                return Results.Ok(new { ok = false, error = (string?)ex.Message });
            }
        }).RequireRateLimiting("outbound");

        // ---------- Agentes ----------
        admin.MapGet("/agents", async (AppDb db) =>
        {
            var now = DateTimeOffset.UtcNow;
            var latest = ServerVersion;
            return (await db.Agents.AsNoTracking().OrderBy(a => a.Name).ToListAsync()).Select(a => new
            {
                a.Id, a.Name, a.KeyPrefix, a.LastSeen, a.Version,
                Online = a.LastSeen != null && now - a.LastSeen < DashboardBuilder.AgentOfflineAfter,
                // Servidor e agente saem juntos em cada versão: agente mais antigo que o servidor = atualizar.
                Outdated = VersionRules.IsOutdated(a.Version, latest),
                LatestVersion = latest,
            });
        });

        admin.MapPost("/agents", async (AgentInput input, AppDb db, ClaimsPrincipal u) =>
        {
            if (string.IsNullOrWhiteSpace(input.Name)) return Problem("Informe um nome para o agente.");
            var key = Keys.NewAgentKey();
            var agent = new Agent { TenantId = Tenant(u), Name = input.Name.Trim(), KeyHash = Keys.Hash(key), KeyPrefix = key[..10] };
            db.Agents.Add(agent);
            await db.SaveChangesAsync();
            return Results.Ok(new { agent.Id, agent.Name, Key = key });
        });

        admin.MapDelete("/agents/{id:guid}", async (Guid id, AppDb db, ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            var n = await db.Agents.Where(a => a.Id == id).ExecuteDeleteAsync();
            b.RequestUpdate(Tenant(u));
            return n == 0 ? Results.NotFound() : Results.NoContent();
        });

        // ---------- Geolocalização ----------
        admin.MapGet("/geocode", (string q, Geocoder geo, CancellationToken ct) =>
            geo.SearchAsync(q.Length > 200 ? q[..200] : q, ct)).RequireRateLimiting("outbound");

        // CEP → rua, bairro, cidade e UF (preenche o cadastro da filial sozinho).
        admin.MapGet("/cep/{cep}", async (string cep, Geocoder geo, CancellationToken ct) =>
        {
            var (info, unavailable) = await geo.CepLookupAsync(cep, ct);
            return info is not null ? Results.Ok(info)
                : unavailable ? Results.Json(new { error = "O servidor não conseguiu consultar o CEP (sem acesso ao viacep.com.br)." }, statusCode: 502)
                : Results.NotFound(new { error = "CEP não encontrado." });
        }).RequireRateLimiting("outbound");

        // ---------- Zabbix ----------
        admin.MapPost("/zabbix/preview", async (ZabbixPreviewInput input, AppDb db, ZabbixClient zabbix, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(input.Url) || string.IsNullOrWhiteSpace(input.Token))
                return Problem("Informe o endereço do Zabbix e o token de API.");
            var imported = (await db.Devices.Where(d => d.ZabbixHostId != null).Select(d => d.ZabbixHostId!).ToListAsync(ct)).ToHashSet();
            var sites = await db.Sites.Where(s => s.ZabbixGroupId != null).ToDictionaryAsync(s => s.ZabbixGroupId!, s => s.Id, ct);
            try { return Results.Ok(await zabbix.PreviewAsync(input.Url, input.Token, imported, sites, ct)); }
            catch (ZabbixException ex) { return Problem(ex.Message); }
        }).RequireRateLimiting("outbound");

        admin.MapPost("/zabbix/import", async (ZabbixImportInput input, AppDb db, ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            var tenantId = Tenant(u);
            var sitesByGroup = await db.Sites.Where(s => s.ZabbixGroupId != null).ToDictionaryAsync(s => s.ZabbixGroupId!);
            var sitesCreated = 0;
            foreach (var s in input.Sites ?? [])
            {
                if (sitesByGroup.ContainsKey(s.GroupId) || string.IsNullOrWhiteSpace(s.Name)) continue;
                var site = new Site { TenantId = tenantId, Name = s.Name.Trim(), ZabbixGroupId = s.GroupId, Latitude = s.Latitude, Longitude = s.Longitude };
                db.Sites.Add(site);
                sitesByGroup[s.GroupId] = site;
                sitesCreated++;
            }
            var imported = (await db.Devices.Where(d => d.ZabbixHostId != null).Select(d => d.ZabbixHostId!).ToListAsync()).ToHashSet();
            var devicesCreated = 0;
            foreach (var d in input.Devices ?? [])
            {
                if (imported.Contains(d.HostId) || !sitesByGroup.TryGetValue(d.GroupId, out var site)) continue;
                if (!HostValidation.IsValidTarget(d.Ip)) continue;
                db.Devices.Add(new Device
                {
                    TenantId = tenantId, SiteId = site.Id, Name = d.Name.Trim(), Ip = d.Ip.Trim(), Category = d.Category,
                    Sector = string.IsNullOrWhiteSpace(d.Sector) ? null : d.Sector.Trim(), ZabbixHostId = d.HostId,
                    TcpPort = CategoryInfo.DefaultTcpPort(d.Category), SnmpEnabled = d.SnmpEnabled,
                    SnmpCommunity = d.SnmpEnabled ? d.SnmpCommunity ?? "public" : null,
                    // Categoria "Link" (sugerida pelo nome/template ou escolhida na tela) = link da filial: entra como
                    // principal e sem operadora (a TI escolhe a operadora depois no cadastro do equipamento).
                    IsLink = d.Category == DeviceCategory.Link, LinkRole = LinkRole.Primary,
                    MayBeOff = d.Category == DeviceCategory.Notebook,
                    LinkSince = d.Category == DeviceCategory.Link ? DateTimeOffset.UtcNow : null,
                });
                imported.Add(d.HostId);
                devicesCreated++;
            }
            await db.SaveChangesAsync();
            b.RequestUpdate(tenantId);
            return Results.Ok(new { sitesCreated, devicesCreated });
        });

        // ---------- Histórico ----------
        admin.MapGet("/outages", async (int? days, AppDb db, ClaimsPrincipal u) =>
        {
            var period = TimeSpan.FromDays(Math.Clamp(days ?? 30, 1, 365));
            var now = DateTimeOffset.UtcNow;
            var from = now - period;
            var outages = await db.Outages.AsNoTracking()
                .Where(o => o.StartedAt >= from || o.EndedAt == null || o.EndedAt >= from)
                .OrderByDescending(o => o.StartedAt).Take(2000).ToListAsync();
            var devices = await db.Devices.AsNoTracking().ToDictionaryAsync(d => d.Id);
            var sites = await db.Sites.AsNoTracking().ToListAsync();
            var siteNames = sites.ToDictionary(s => s.Id, s => s.Name);

            var items = outages.Select(o =>
            {
                var d = devices.GetValueOrDefault(o.DeviceId);
                var start = o.StartedAt < from ? from : o.StartedAt;
                return new
                {
                    o.Id, SiteName = siteNames.GetValueOrDefault(o.SiteId, "?"), DeviceName = d?.Name ?? "(removido)",
                    Ip = d?.Ip ?? "", Category = d?.Category ?? DeviceCategory.Other, o.Status, o.Reason, o.StartedAt, o.EndedAt,
                    DurationSeconds = (long)((o.EndedAt ?? now) - o.StartedAt).TotalSeconds,
                };
            }).ToList();

            var availability = await LinkAvailabilityAsync(db, Tenant(u), from, now);
            return Results.Ok(new { items, availability });
        });

        // ---------- Configurações ----------
        admin.MapGet("/settings", async (AppDb db, ClaimsPrincipal u, HttpContext http, IConfiguration config) =>
        {
            var t = await db.Tenants.FirstAsync(x => x.Id == Tenant(u));
            return Results.Ok(new { tenantName = t.Name, tvUrl = TvUrl(http, config, t.TvToken) });
        });

        admin.MapPut("/settings", async (SettingsInput input, AppDb db, ClaimsPrincipal u) =>
        {
            if (string.IsNullOrWhiteSpace(input.TenantName)) return Problem("Informe o nome da empresa.");
            var t = await db.Tenants.FirstAsync(x => x.Id == Tenant(u));
            t.Name = input.TenantName.Trim();
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        admin.MapPost("/settings/tv-token", async (AppDb db, ClaimsPrincipal u, HttpContext http, IConfiguration config,
            IMemoryCache cache) =>
        {
            var t = await db.Tenants.FirstAsync(x => x.Id == Tenant(u));
            var old = t.TvToken;
            t.TvToken = Keys.NewTvToken();
            await db.SaveChangesAsync();
            // TVs com o link antigo perdem o acesso (cookie revalidado; tempo real deixa de receber atualizações).
            SessionValidation.ForgetTv(cache, t.Id, old);
            return Results.Ok(new { tvUrl = TvUrl(http, config, t.TvToken) });
        });
    }

    private static string TvUrl(HttpContext http, IConfiguration config, string token)
    {
        var configured = config["App:PublicUrl"];
        var baseUrl = string.IsNullOrWhiteSpace(configured)
            ? $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}"
            : configured.TrimEnd('/');
        return $"{baseUrl}/api/tv/enter?k={token}";
    }

    private static IResult Problem(string message) => Results.BadRequest(new { error = message });

    private static IResult? Validate(SiteInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Name)) return Problem("Informe o nome da unidade.");
        if (SiteNames.Clean(i.Name).Length > SiteNames.MaxLength) return Problem($"Nome da filial: use no máximo {SiteNames.MaxLength} caracteres.");
        if (i.Latitude is < -90 or > 90 || i.Longitude is < -180 or > 180) return Problem("Coordenadas inválidas.");
        return null;
    }

    private static readonly string[] AllLevels = [nameof(AlertLevel.Critical), nameof(AlertLevel.High), nameof(AlertLevel.Warning)];

    private static void ApplyChannelOptions(NotificationChannel ch, ChannelInput i, SecretBox secrets)
    {
        ch.Levels = (i.Levels ?? [nameof(AlertLevel.Critical)]).Where(AllLevels.Contains).Distinct().ToArray();
        ch.NotifyRecovery = i.NotifyRecovery;
        if (i.Type == ChannelType.Telegram && !string.IsNullOrWhiteSpace(i.Secret)) ch.SecretProtected = secrets.Protect(i.Secret.Trim());
        if (i.Type != ChannelType.Telegram) ch.SecretProtected = null;
    }

    private static IResult? Validate(ChannelInput i, SecurityOptions sec, bool isNew = false)
    {
        if (i.Levels is { } lv && !lv.Any(AllLevels.Contains)) return Problem("Escolha pelo menos um nível de aviso.");
        if (i.Type == ChannelType.Telegram)
        {
            if (string.IsNullOrWhiteSpace(i.Name)) return Problem("Informe um nome para o canal.");
            if (!System.Text.RegularExpressions.Regex.IsMatch(i.Target?.Trim() ?? "", @"^(-?\d{3,20}|@[A-Za-z0-9_]{5,32})$"))
                return Problem("Informe o chat id do Telegram (ex.: -1001234567890) ou o @canal.");
            if (isNew && string.IsNullOrWhiteSpace(i.Secret)) return Problem("Informe o token do bot do Telegram.");
            if (!string.IsNullOrWhiteSpace(i.Secret) && !System.Text.RegularExpressions.Regex.IsMatch(i.Secret.Trim(), @"^\d{5,15}:[A-Za-z0-9_-]{30,64}$"))
                return Problem("Token do bot inválido. Ele tem o formato 123456789:ABC... (fornecido pelo @BotFather).");
            return null;
        }
        if (string.IsNullOrWhiteSpace(i.Name)) return Problem("Informe um nome para o canal.");
        if (i.Target is null || i.Target.Length > 2000) return Problem("Destino do aviso inválido.");
        if (i.Type == ChannelType.Teams && OutboundGuard.ValidateTeamsUrl(i.Target, sec.TeamsAllowedHosts) is { } teamsErr)
            return Problem(teamsErr);
        if (i.Type == ChannelType.Email)
        {
            var emails = (i.Target ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (emails.Length == 0 || emails.Any(e => !MimeKit.MailboxAddress.TryParse(e, out _) || !e.Contains('@')))
                return Problem("Informe e-mails válidos separados por vírgula.");
            if (emails.Length > 20) return Problem("No máximo 20 e-mails por canal.");
        }
        return null;
    }

    private static async Task ApplyAsync(AppDb db, Site site, SiteInput i)
    {
        site.Name = i.Name.Trim();
        site.City = i.City?.Trim();
        site.State = i.State?.Trim().ToUpperInvariant();
        site.Address = i.Address?.Trim();
        site.Latitude = i.Latitude;
        site.Longitude = i.Longitude;
        site.IsHeadquarters = i.IsHeadquarters;
        // Compatibilidade (formulário antigo): o equipamento indicado vira link da filial; os outros links continuam.
        if (i.GatewayDeviceId is { } g && await db.Devices.FirstOrDefaultAsync(d => d.Id == g && d.SiteId == site.Id) is { } gw
            && !gw.IsLink)
        {
            gw.IsLink = true;
            gw.LinkSince = DateTimeOffset.UtcNow;
        }
        if (i.IsHeadquarters)
            await db.Sites.Where(s => s.Id != site.Id && s.IsHeadquarters)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsHeadquarters, false));
    }

    internal static async Task<IResult?> ApplyAsync(AppDb db, Device d, DeviceInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Name)) return Problem("Informe o nome do equipamento.");
        var ip = i.Ip?.Trim() ?? "";
        if (!HostValidation.IsValidTarget(ip))
            return Problem("IP ou nome de host inválido.");
        if (!await db.Sites.AnyAsync(s => s.Id == i.SiteId)) return Problem("Unidade não encontrada.");
        if (i.TcpPort is < 1 or > 65535) return Problem("Porta TCP inválida.");
        if (i.Method == CheckMethod.Tcp && i.TcpPort is null) return Problem("Informe a porta TCP.");
        if (i.UplinkSwitchId is { } sw && !await db.Devices.AnyAsync(x => x.Id == sw && x.Category == DeviceCategory.Switch))
            return Problem("Switch de ligação não encontrado.");

        d.SiteId = i.SiteId;
        d.Name = i.Name.Trim();
        d.Sector = string.IsNullOrWhiteSpace(i.Sector) ? null : i.Sector.Trim();
        d.Ip = ip;
        d.Category = i.Category;
        d.Method = i.Method;
        d.TcpPort = i.TcpPort;
        d.IsCritical = i.IsCritical;
        d.Enabled = i.Enabled;
        d.SnmpEnabled = i.SnmpEnabled;
        d.SnmpCommunity = string.IsNullOrWhiteSpace(i.SnmpCommunity) ? null : i.SnmpCommunity.Trim();
        d.SnmpVersion = i.SnmpVersion is 1 ? 1 : 2;
        d.UplinkSwitchId = i.UplinkSwitchId == d.Id ? null : i.UplinkSwitchId;
        d.UplinkPort = string.IsNullOrWhiteSpace(i.UplinkPort) ? null : i.UplinkPort.Trim();
        if (i.GroupId is { } gid && !await db.DeviceGroups.AnyAsync(g => g.Id == gid)) return Problem("Grupo não encontrado.");
        d.GroupId = i.GroupId;
        // "porta de entrada" = link da filial (pode haver vários). LinkSince: desde quando é link (relatório de SLA).
        if (i.IsGateway && !d.IsLink) d.LinkSince = DateTimeOffset.UtcNow;
        else if (!i.IsGateway) d.LinkSince = null;
        d.IsLink = i.IsGateway;
        // Ausente (clientes antigos): notebook novo já vem como "pode ficar desligado"; nos demais, mantém o valor.
        d.MayBeOff = !d.IsLink && (i.MayBeOff ?? (db.Entry(d).State == EntityState.Detached ? d.Category == DeviceCategory.Notebook : d.MayBeOff));
        // Nº de série/garantia: ausente (null) = mantém; "" = limpa (telas antigas e importação não mexem).
        if (i.SerialNumber is not null)
        {
            var serial = i.SerialNumber.Trim();
            if (serial.Length > 60) return Problem("Número de série muito longo (até 60 caracteres).");
            d.SerialNumber = serial.Length == 0 ? null : serial;
        }
        if (i.WarrantyUntil is not null)
        {
            DateOnly? until = null;
            if (i.WarrantyUntil.Trim().Length > 0)
            {
                if (!DateOnly.TryParseExact(i.WarrantyUntil.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var parsed) || parsed.Year is < 2000 or > 2100)
                    return Problem("Data de garantia inválida.");
                until = parsed;
            }
            if (d.WarrantyUntil != until) d.WarrantyAlertStage = null; // data nova: avisos recomeçam
            d.WarrantyUntil = until;
        }
        if (i.IsGateway)
        {
            if (ProviderRules.ValidateLinkFields(i.CircuitId, i.BandwidthMbps) is { } linkErr) return Problem(linkErr);
            if (i.LinkProviderId is { } pid && !await ProviderRules.BelongsAsync(db, pid)) return Problem("Operadora não encontrada");
            d.LinkProviderId = i.LinkProviderId;
            d.LinkRole = Enum.IsDefined(i.LinkRole) ? i.LinkRole : LinkRole.Primary;
            d.CircuitId = ProviderRules.Trim(i.CircuitId);
            d.BandwidthMbps = i.BandwidthMbps;
            // Velocidade do link: TrafficInterface ausente (null) = mantém (importação/telas antigas); "" = não mede.
            if (i.TrafficInterface is not null)
            {
                var port = i.TrafficInterface.Trim();
                if (TrafficRules.ValidateInterface(port) is { } portErr) return Problem(portErr);
                Guid? source = i.TrafficDeviceId == d.Id ? null : i.TrafficDeviceId;
                if (port.Length > 0 && source is { } sid2)
                {
                    var src = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sid2);
                    if (src is null) return Problem("Equipamento do tráfego não encontrado.");
                    if (!src.SnmpEnabled) return Problem($"Ative o SNMP em \"{src.Name}\" para ler o tráfego do link.");
                }
                else if (port.Length > 0 && !i.SnmpEnabled)
                    return Problem("Para ler o tráfego no próprio link, ative o SNMP dele ou escolha o roteador/firewall.");
                d.TrafficInterface = port.Length == 0 ? null : port;
                d.TrafficDeviceId = port.Length == 0 ? null : source;
            }
        }
        else
        {
            d.LinkProviderId = null; d.LinkRole = LinkRole.Primary; d.CircuitId = null; d.BandwidthMbps = null;
            d.TrafficDeviceId = null; d.TrafficInterface = null;
        }
        return null;
    }

    private static async Task<SiteLinks> LoadLinksAsync(AppDb db, Guid tenantId, IEnumerable<Guid>? siteIds) =>
        await SiteLinks.LoadAsync(db, tenantId, siteIds, await MonitoringScope.LoadAsync(db, tenantId));

    /// <summary>gatewayDeviceId/linkProvider de compatibilidade: o link principal e a operadora dele (ou o texto antigo).</summary>
    private static SiteDto ToDto(Site s, int count, SiteLinks links)
    {
        var primary = links.PrimaryLinkId(s.Id);
        var provider = (primary is { } p ? links.ProviderName(p) : null) ?? s.LinkProvider;
        return new(s.Id, s.Name, s.City, s.State, s.Address, s.Latitude, s.Longitude,
            s.IsHeadquarters, primary, count, provider);
    }

    internal sealed record SiteAvailability(Guid SiteId, string SiteName, double Percent);

    /// <summary>
    /// Disponibilidade do link por filial (Histórico), igual ao relatório de SLA: só links MONITORADOS; a filial fica
    /// fora quando TODOS os links estão fora; cada link conta desde que virou link (a filial, desde o link mais antigo).
    /// Diferente do relatório, não desconta períodos sem monitoramento.
    /// </summary>
    internal static async Task<List<SiteAvailability>> LinkAvailabilityAsync(AppDb db, Guid tenantId, DateTimeOffset from, DateTimeOffset now)
    {
        var links = await LoadLinksAsync(db, tenantId, null);
        var sites = await db.Sites.AsNoTracking().Where(s => s.TenantId == tenantId).ToListAsync();
        var withLinks = sites.Where(s => links.LinksOf(s.Id).Count > 0).ToList();
        var ids = withLinks.SelectMany(s => links.LinksOf(s.Id)).Select(d => d.Id).ToList();
        var outages = await db.Outages.AsNoTracking()
            .Where(o => o.TenantId == tenantId && o.Status == DeviceStatus.Down && ids.Contains(o.DeviceId)
                        && o.StartedAt < now && (o.EndedAt == null || o.EndedAt > from))
            .ToListAsync();
        var down = outages.GroupBy(o => o.DeviceId)
            .ToDictionary(g => g.Key, g => Intervals.Merge(g.Select(o => new Interval(o.StartedAt, o.EndedAt ?? now))));
        return withLinks.OrderBy(s => s.Name).Select(s =>
        {
            var l = links.LinksOf(s.Id);
            var siteStart = l.Min(d => Intervals.LinkStart(from, d.LinkSince));
            var allDown = Intervals.SiteDown(
                l.Select(d => (down.GetValueOrDefault(d.Id) ?? [], Intervals.LinkStart(from, d.LinkSince))).ToList(), siteStart);
            var period = now - siteStart;
            var pct = period <= TimeSpan.Zero ? 100
                : Math.Round(100 * (1 - Intervals.Overlap(siteStart, now, allDown) / period), 2);
            return new SiteAvailability(s.Id, s.Name, Math.Clamp(pct, 0, 100));
        }).ToList();
    }

    internal static async Task<IResult> CreateProviderAsync(AppDb db, Guid tenantId, ProviderInput input)
    {
        var existing = await db.LinkProviders.Select(p => p.Name).ToListAsync();
        if (ProviderRules.Validate(input, existing) is { } err) return Problem(err);
        var p = new LinkProvider { TenantId = tenantId };
        ApplyProvider(p, input);
        db.LinkProviders.Add(p);
        if (!await SaveProviderAsync(db)) return Problem(ProviderRules.DuplicateName);
        return Results.Ok(ToDto(p, 0));
    }

    internal static async Task<IResult> UpdateProviderAsync(AppDb db, Guid id, ProviderInput input)
    {
        var p = await db.LinkProviders.FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return Results.NotFound();
        var existing = await db.LinkProviders.Where(x => x.Id != id).Select(x => x.Name).ToListAsync();
        if (ProviderRules.Validate(input, existing, currentName: p.Name) is { } err) return Problem(err);
        ApplyProvider(p, input);
        if (!await SaveProviderAsync(db)) return Problem(ProviderRules.DuplicateName);
        return Results.Ok(ToDto(p, await db.Devices.CountAsync(d => d.IsLink && d.LinkProviderId == id)));
    }

    /// <summary>Grava; false = outro pedido criou/renomeou ao mesmo tempo uma operadora com o mesmo nome (índice único).</summary>
    private static async Task<bool> SaveProviderAsync(AppDb db)
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException ex) when (ProviderRules.IsUniqueViolation(ex))
        {
            return false;
        }
    }

    private static void ApplyProvider(LinkProvider p, ProviderInput i)
    {
        p.Name = SiteNames.Clean(i.Name);
        p.SupportPhone = ProviderRules.Trim(i.SupportPhone);
        p.SupportEmail = ProviderRules.Trim(i.SupportEmail);
        p.ContractNumber = ProviderRules.Trim(i.ContractNumber);
        p.ContractRepairHours = i.ContractRepairHours;
        p.Notes = ProviderRules.Trim(i.Notes);
    }

    private static ProviderDto ToDto(LinkProvider p, int linkCount) => new(p.Id, p.Name, p.SupportPhone, p.SupportEmail,
        p.ContractNumber, p.ContractRepairHours, p.Notes, linkCount);

    private static DeviceDto ToDto(Device d) => ToDto(d, null);

    private static DeviceDto ToDto(Device d, MonitoringScope? scope)
    {
        DeviceDetails? details = null;
        if (d.State?.DetailsJson is { } json)
        {
            try { details = JsonSerializer.Deserialize<DeviceDetails>(json, JsonDefaults.Options); }
            catch (JsonException) { }
        }
        return new DeviceDto(d.Id, d.SiteId, d.Site?.Name ?? "", d.Name, d.Sector, d.Ip, d.Category, d.Method, d.TcpPort,
            d.IsCritical, d.Enabled, d.SnmpEnabled, d.SnmpCommunity, d.SnmpVersion, d.UplinkSwitchId, d.UplinkPort,
            d.IsLink, d.State?.Status ?? DeviceStatus.Unknown, d.State?.Reason, d.State?.Since,
            d.State?.LatencyMs, d.State?.LossPercent, details, d.GroupId, scope?.IsMonitored(d) ?? d.Enabled,
            d.LinkProviderId, d.LinkRole, d.CircuitId, d.BandwidthMbps, d.MayBeOff,
            SerialNumber: d.SerialNumber, WarrantyUntil: d.WarrantyUntil,
            TrafficDeviceId: d.TrafficDeviceId, TrafficInterface: d.TrafficInterface);
    }

    private static ChannelDto ToDto(NotificationChannel c) => new(c.Id, c.Type, c.Name, c.Target, c.Enabled,
        c.Levels ?? [], c.NotifyRecovery, c.SecretProtected is not null);
}

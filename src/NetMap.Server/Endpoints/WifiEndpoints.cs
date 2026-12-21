using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Server.Endpoints;

/// <summary>
/// Antenas (ExtremeCloud IQ) e mapa de calor: integração (<c>/api/wifi/settings</c>, só administrador), plantas por filial
/// (<c>/api/sites/{id}/floorplans</c>, <c>/api/floorplans/{id}</c>), dados para o mapa e a TV (<c>/api/sites/{id}/wifi</c>,
/// <c>/api/wifi/overview</c>) e o relatório de horário de pico (<c>/api/reports/wifi</c>).
/// </summary>
public static class WifiEndpoints
{
    public sealed record WifiSettingsDto(bool Enabled, string ApiUrl, bool HasToken, DateTimeOffset? LastSyncAt, DateTimeOffset? LastOkAt,
        string? LastError, int ApsFound, int ApsMatched, IReadOnlyList<XiqAp> Unmatched);
    /// <summary>Token: null = mantém, "" = apaga.</summary>
    public sealed record WifiSettingsInput(bool Enabled, string? ApiUrl, string? Token);
    public sealed record FloorPlanDto(Guid Id, Guid SiteId, string Name, int SortOrder, int Width, int Height, DateTimeOffset UpdatedAt);
    public sealed record FloorPlanInput(string? Name, int? SortOrder);
    public sealed record WifiApDto(Guid DeviceId, string Name, string Ip, DeviceStatus Status, Guid? FloorPlanId, double? X, double? Y,
        int? Clients, bool? Connected, DateTimeOffset? At, int WarnAbove, int FullAbove, bool CustomLimits, WifiLevel? Level);
    public sealed record SiteWifiDto(Guid SiteId, string SiteName, IReadOnlyList<FloorPlanDto> Plans, IReadOnlyList<WifiApDto> Aps,
        int Clients, bool Integration);
    public sealed record WifiHistoryDto(IReadOnlyList<DateTimeOffset> Hours, IReadOnlyDictionary<Guid, IReadOnlyList<double?>> Aps);
    public sealed record WifiLimitsInput(int? WarnAbove, int? FullAbove);
    public sealed record WifiApReportRow(Guid DeviceId, string Name, string SiteName, string? PlanName, double? Average, int? Max,
        int? PeakWeekday, int? PeakHour, double? PeakAverage);
    public sealed record WifiTotalRow(DateTimeOffset At, double Clients);
    public sealed record WifiHourRow(Guid DeviceId, DateTimeOffset Hour, double Clients, int Max, int Samples);
    public sealed record WifiReportDto(WifiPeakHours Peak, IReadOnlyList<WifiApReportRow> Aps, string TimeZoneId, int Days);

    private static Guid Tenant(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(Claims.Tenant)!);
    private static IResult Problem(string message) => Results.BadRequest(new { error = message });

    public static void MapWifi(this WebApplication app)
    {
        var read = app.MapGroup("/api").RequireAuthorization();
        var admin = app.MapGroup("/api").RequireAuthorization("admin");

        // ---------- Integração ExtremeCloud IQ ----------
        admin.MapGet("/wifi/settings", async (ClaimsPrincipal u, AppDb db, CancellationToken ct) =>
            Results.Ok(ToDto(await db.WifiSettings.AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == Tenant(u), ct)
                ?? new WifiSettings { TenantId = Tenant(u) })));

        admin.MapPut("/wifi/settings", async (WifiSettingsInput input, ClaimsPrincipal u, AppDb db, SecretBox secrets, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var url = string.IsNullOrWhiteSpace(input.ApiUrl) ? new WifiSettings().ApiUrl : input.ApiUrl.Trim().TrimEnd('/');
            try { XiqClient.BaseUri(url); } catch (XiqException ex) { return Problem(ex.Message); }
            if (url.Length > 200) return Problem("Endereço da API muito longo.");
            if (input.Token is { Length: > 4000 }) return Problem("Chave da API muito longa.");
            var s = await db.WifiSettings.FirstOrDefaultAsync(x => x.TenantId == tenant, ct);
            if (s is null) db.WifiSettings.Add(s = new WifiSettings { TenantId = tenant });
            if (s.ApiUrl != url) s.LastError = null;
            s.ApiUrl = url;
            if (input.Token is not null) s.TokenProtected = secrets.Protect(input.Token.Trim());
            if (input.Enabled && s.TokenProtected is null) return Problem("Informe a chave da API do ExtremeCloud IQ para ligar a leitura.");
            s.Enabled = input.Enabled;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(s));
        });

        admin.MapPost("/wifi/sync", async (ClaimsPrincipal u, AppDb db, WifiSync sync, CancellationToken ct) =>
        {
            var r = await sync.SyncAsync(Tenant(u), ct);
            var s = await db.WifiSettings.AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == Tenant(u), ct);
            return Results.Ok(new { ok = r.Ok, error = r.Error, found = r.Found, matched = r.Matched, clients = r.Clients,
                settings = s is null ? null : ToDto(s) });
        }).RequireRateLimiting("outbound");

        // ---------- Plantas ----------
        read.MapGet("/sites/{id:guid}/wifi", async (Guid id, AppDb db, CancellationToken ct) =>
        {
            var site = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);
            if (site is null) return Results.NotFound();
            return Results.Ok(await BuildSiteAsync(db, site, DateTimeOffset.UtcNow, ct));
        });

        // TV: filiais com planta e antena posicionada (rodízio da visão Wi-Fi).
        read.MapGet("/wifi/overview", async (AppDb db, CancellationToken ct) =>
        {
            var siteIds = await db.Devices.AsNoTracking().Where(d => d.FloorPlanId != null && d.PlanX != null && d.Enabled)
                .Select(d => d.SiteId).Distinct().ToListAsync(ct);
            var sites = await db.Sites.AsNoTracking().Where(s => siteIds.Contains(s.Id)).OrderByDescending(s => s.IsHeadquarters).ThenBy(s => s.Name).ToListAsync(ct);
            var now = DateTimeOffset.UtcNow;
            var list = new List<SiteWifiDto>();
            foreach (var s in sites) list.Add(await BuildSiteAsync(db, s, now, ct));
            return Results.Ok(list);
        });

        read.MapGet("/floorplans/{id:guid}/image", async (Guid id, AppDb db, HttpContext http, CancellationToken ct) =>
        {
            var p = await db.FloorPlans.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.Image, x.ContentType, x.UpdatedAt }).FirstOrDefaultAsync(ct);
            if (p is null) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=86400";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(p.Image, p.ContentType, lastModified: p.UpdatedAt);
        });

        read.MapGet("/sites/{id:guid}/wifi/history", async (Guid id, int? hours, AppDb db, CancellationToken ct) =>
        {
            var h = Math.Clamp(hours ?? 24, 1, 72);
            var now = DateTimeOffset.UtcNow;
            var end = new DateTimeOffset(now.UtcTicks - now.UtcTicks % TimeSpan.TicksPerHour, TimeSpan.Zero);
            var from = end.AddHours(-(h - 1));
            var ids = await db.Devices.AsNoTracking().Where(d => d.SiteId == id).Select(d => d.Id).ToListAsync(ct);
            var rows = await db.WifiClientSamples.AsNoTracking().Where(x => ids.Contains(x.DeviceId) && x.BucketStart >= from)
                .Select(x => new { x.DeviceId, x.BucketStart, x.Clients }).ToListAsync(ct);
            var hoursList = Enumerable.Range(0, h).Select(i => from.AddHours(i)).ToList();
            var aps = rows.GroupBy(r => r.DeviceId).ToDictionary(g => g.Key, g => (IReadOnlyList<double?>)hoursList.Select(hs =>
            {
                var inHour = g.Where(r => r.BucketStart >= hs && r.BucketStart < hs.AddHours(1)).ToList();
                return inHour.Count == 0 ? (double?)null : Math.Round(inHour.Average(r => r.Clients), 1);
            }).ToList());
            return Results.Ok(new WifiHistoryDto(hoursList, aps));
        });

        admin.MapPost("/sites/{id:guid}/floorplans", async (Guid id, HttpRequest req, AppDb db, ClaimsPrincipal u, StatusBroadcaster b, CancellationToken ct) =>
        {
            if (!await db.Sites.AnyAsync(s => s.Id == id, ct)) return Results.NotFound();
            if (!req.HasFormContentType) return Problem("Envie a imagem da planta.");
            var form = await req.ReadFormAsync(ct);
            var file = form.Files.FirstOrDefault();
            if (file is null || file.Length == 0) return Problem("Envie a imagem da planta.");
            if (file.Length > WifiRules.MaxPlanBytes) return Problem("A planta deve ter no máximo 10 MB.");
            var count = await db.FloorPlans.CountAsync(p => p.SiteId == id, ct);
            if (count >= WifiRules.MaxPlansPerSite) return Problem($"Cada filial pode ter no máximo {WifiRules.MaxPlansPerSite} plantas.");
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var bytes = ms.ToArray();
            var (plan, error) = BuildPlan(bytes, form["name"].ToString(), $"Andar {count + 1}");
            if (plan is null) return Problem(error!);
            plan.TenantId = Tenant(u);
            plan.SiteId = id;
            plan.SortOrder = count;
            db.FloorPlans.Add(plan);
            await db.SaveChangesAsync(ct);
            b.RequestUpdate(plan.TenantId);
            return Results.Ok(ToDto(plan));
        }).DisableAntiforgery();

        // Troca a imagem (mantém as antenas posicionadas).
        admin.MapPut("/floorplans/{id:guid}/image", async (Guid id, HttpRequest req, AppDb db, CancellationToken ct) =>
        {
            var p = await db.FloorPlans.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (p is null) return Results.NotFound();
            if (!req.HasFormContentType) return Problem("Envie a imagem da planta.");
            var form = await req.ReadFormAsync(ct);
            var file = form.Files.FirstOrDefault();
            if (file is null || file.Length == 0) return Problem("Envie a imagem da planta.");
            if (file.Length > WifiRules.MaxPlanBytes) return Problem("A planta deve ter no máximo 10 MB.");
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var (plan, error) = BuildPlan(ms.ToArray(), p.Name, p.Name);
            if (plan is null) return Problem(error!);
            (p.Image, p.ContentType, p.Width, p.Height, p.UpdatedAt) = (plan.Image, plan.ContentType, plan.Width, plan.Height, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(p));
        }).DisableAntiforgery();

        admin.MapPut("/floorplans/{id:guid}", async (Guid id, FloorPlanInput input, AppDb db, StatusBroadcaster b, CancellationToken ct) =>
        {
            var p = await db.FloorPlans.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (p is null) return Results.NotFound();
            if (input.Name is not null)
            {
                var name = input.Name.Trim();
                if (name.Length == 0) return Problem("Informe o nome da planta (ex.: Térreo).");
                if (name.Length > WifiRules.MaxPlanNameLength) return Problem($"Nome da planta: no máximo {WifiRules.MaxPlanNameLength} caracteres.");
                p.Name = name;
            }
            if (input.SortOrder is { } o) p.SortOrder = Math.Clamp(o, 0, 1000);
            await db.SaveChangesAsync(ct);
            b.RequestUpdate(p.TenantId);
            return Results.Ok(ToDto(p));
        });

        admin.MapDelete("/floorplans/{id:guid}", async (Guid id, AppDb db, StatusBroadcaster b, CancellationToken ct) =>
        {
            var p = await db.FloorPlans.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (p is null) return Results.NotFound();
            await db.Devices.Where(d => d.FloorPlanId == id)
                .ExecuteUpdateAsync(x => x.SetProperty(d => d.FloorPlanId, (Guid?)null).SetProperty(d => d.PlanX, (double?)null).SetProperty(d => d.PlanY, (double?)null), ct);
            db.FloorPlans.Remove(p);
            await db.SaveChangesAsync(ct);
            b.RequestUpdate(p.TenantId);
            return Results.NoContent();
        });

        // Posição das antenas na planta. x/y vazios = tira a antena desta planta.
        admin.MapPut("/floorplans/{id:guid}/aps", async (Guid id, List<WifiPlacement> input, AppDb db, StatusBroadcaster b, CancellationToken ct) =>
        {
            var p = await db.FloorPlans.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (p is null) return Results.NotFound();
            if (input.Count > 500) return Problem("Muitas antenas de uma vez.");
            if (input.Any(x => !WifiRules.ValidPosition(x.X, x.Y))) return Problem("Posição inválida na planta.");
            var ids = input.Select(x => x.DeviceId).Distinct().ToList();
            var devices = await db.Devices.Where(d => ids.Contains(d.Id)).ToListAsync(ct);
            if (devices.Count != ids.Count || devices.Any(d => d.SiteId != p.SiteId)) return Problem("A antena precisa ser desta filial.");
            foreach (var x in input)
            {
                var d = devices.First(v => v.Id == x.DeviceId);
                if (x.X is null)
                {
                    if (d.FloorPlanId == id) (d.FloorPlanId, d.PlanX, d.PlanY) = (null, null, null);
                }
                else (d.FloorPlanId, d.PlanX, d.PlanY) = (id, Math.Round(x.X.Value, 4), Math.Round(x.Y!.Value, 4));
            }
            await db.SaveChangesAsync(ct);
            b.RequestUpdate(p.TenantId);
            return Results.NoContent();
        });

        admin.MapPut("/devices/{id:guid}/wifi-limits", async (Guid id, WifiLimitsInput input, AppDb db, StatusBroadcaster b, CancellationToken ct) =>
        {
            var d = await db.Devices.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (d is null) return Results.NotFound();
            if (WifiRules.ValidateThresholds(input.WarnAbove, input.FullAbove) is { } err) return Problem(err);
            (d.WifiWarnAbove, d.WifiFullAbove) = (input.WarnAbove, input.FullAbove);
            await db.SaveChangesAsync(ct);
            b.RequestUpdate(d.TenantId);
            return Results.NoContent();
        });

        // ---------- Relatório: horário de pico ----------
        admin.MapGet("/reports/wifi", async (DateOnly? from, DateOnly? to, Guid? siteId, Guid? planId, string? site, AppDb db, ClaimsPrincipal u,
            ILogger<SlaReportBuilder> log, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var tzId = await db.SlaSettings.AsNoTracking().Where(x => x.TenantId == tenant).Select(x => x.TimeZoneId).FirstOrDefaultAsync(ct);
            var tz = SlaReportBuilder.ResolveZone(tzId, log);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz).DateTime);
            var t = to ?? today;
            var f = from ?? t.AddDays(-29);
            if (f > t) return Problem("A data inicial é depois da data final.");
            if (t.DayNumber - f.DayNumber > 366) return Problem("Escolha um período de até um ano.");
            return Results.Ok(await BuildReportAsync(db, tenant, tz, f, t, siteId, planId, site, ct));
        });
    }

    /// <summary>Relatório de horário de pico (soma das antenas por bloco de 5 min e média por hora de cada antena).</summary>
    internal static async Task<WifiReportDto> BuildReportAsync(AppDb db, Guid tenant, TimeZoneInfo tz, DateOnly f, DateOnly t,
        Guid? siteId, Guid? planId, string? site, CancellationToken ct)
    {
        DateTimeOffset Start(DateOnly d)
        {
            var local = d.ToDateTime(TimeOnly.MinValue);
            return new DateTimeOffset(local, tz.GetUtcOffset(local)).ToUniversalTime();
        }
        var start = Start(f);
        var end = Start(t.AddDays(1));

        var devQ = db.Devices.AsNoTracking().Where(d => d.Enabled);
        if (siteId is { } sid) devQ = devQ.Where(d => d.SiteId == sid);
        if (!string.IsNullOrWhiteSpace(site)) devQ = devQ.Where(d => d.Site!.Name == site);
        if (planId is { } pid) devQ = devQ.Where(d => d.FloorPlanId == pid);
        var devices = await devQ.Select(d => new { d.Id, d.Name, d.SiteId, d.FloorPlanId }).ToListAsync(ct);
        var ids = devices.Select(d => d.Id).ToArray();
        // Agregado no banco (30 dias × muitas antenas = centenas de milhares de blocos de 5 min).
        // SQL direto não passa pelo filtro de empresa: o TenantId vai explícito.
        var totals = await db.Database.SqlQuery<WifiTotalRow>($"""
            SELECT "BucketStart" AS "At", SUM("Clients") AS "Clients" FROM "WifiClientSamples"
            WHERE "TenantId" = {tenant} AND "DeviceId" = ANY({ids}) AND "BucketStart" >= {start} AND "BucketStart" < {end}
            GROUP BY "BucketStart"
            """).ToListAsync(ct);
        var hourly = await db.Database.SqlQuery<WifiHourRow>($"""
            SELECT "DeviceId", date_trunc('hour', "BucketStart") AS "Hour", AVG("Clients") AS "Clients", MAX("MaxClients") AS "Max", COUNT(*)::int AS "Samples"
            FROM "WifiClientSamples"
            WHERE "TenantId" = {tenant} AND "DeviceId" = ANY({ids}) AND "BucketStart" >= {start} AND "BucketStart" < {end}
            GROUP BY "DeviceId", date_trunc('hour', "BucketStart")
            """).ToListAsync(ct);
        var siteNames = await db.Sites.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var planNames = await db.FloorPlans.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        var peak = WifiRules.PeakHours(totals.Select(r => (r.At, r.Clients)), tz);
        var byDevice = hourly.ToLookup(r => r.DeviceId);
        var aps = devices.Where(d => byDevice[d.Id].Any()).Select(d =>
        {
            var rs = byDevice[d.Id].ToList();
            var p = WifiRules.PeakHours(rs.Select(r => (r.Hour, r.Clients)), tz);
            var avg = rs.Sum(r => r.Clients * r.Samples) / Math.Max(1, rs.Sum(r => r.Samples));
            return new WifiApReportRow(d.Id, d.Name, siteNames.GetValueOrDefault(d.SiteId, "?"),
                d.FloorPlanId is { } fp ? planNames.GetValueOrDefault(fp) : null,
                Math.Round(avg, 1), rs.Max(r => r.Max), p.PeakWeekday, p.PeakHour, p.PeakAverage);
        }).OrderByDescending(r => r.PeakAverage).ThenBy(r => r.Name).ToList();
        return new WifiReportDto(peak, aps, tz.Id, t.DayNumber - f.DayNumber + 1);
    }

    internal static (FloorPlan? Plan, string? Error) BuildPlan(byte[] bytes, string? name, string fallbackName)
    {
        var type = WifiRules.ImageType(bytes);
        if (type is null) return (null, "Use uma imagem PNG, JPG ou WebP (o PDF é convertido na tela antes de enviar).");
        if (WifiRules.ImageSize(bytes) is not { } size || size.Width < 1 || size.Height < 1)
            return (null, "Não foi possível ler o tamanho da imagem.");
        if (size.Width > WifiRules.MaxPlanSide || size.Height > WifiRules.MaxPlanSide)
            return (null, $"Imagem grande demais: use no máximo {WifiRules.MaxPlanSide} pixels de cada lado.");
        var n = string.IsNullOrWhiteSpace(name) ? fallbackName : name.Trim();
        if (n.Length > WifiRules.MaxPlanNameLength) n = n[..WifiRules.MaxPlanNameLength];
        return (new FloorPlan { Name = n, ContentType = type, Image = bytes, Width = size.Width, Height = size.Height }, null);
    }

    private static WifiSettingsDto ToDto(WifiSettings s)
    {
        IReadOnlyList<XiqAp> unmatched = [];
        if (!string.IsNullOrEmpty(s.UnmatchedJson))
        {
            try { unmatched = JsonSerializer.Deserialize<List<XiqAp>>(s.UnmatchedJson, JsonDefaults.Options) ?? []; }
            catch (JsonException) { }
        }
        return new WifiSettingsDto(s.Enabled, s.ApiUrl, s.TokenProtected is not null, s.LastSyncAt, s.LastOkAt, s.LastError,
            s.ApsFound, s.ApsMatched, unmatched);
    }

    private static FloorPlanDto ToDto(FloorPlan p) => new(p.Id, p.SiteId, p.Name, p.SortOrder, p.Width, p.Height, p.UpdatedAt);

    /// <summary>Antenas da filial: categoria "Antena" ou qualquer equipamento com leitura do ExtremeCloud IQ ou posição na planta.</summary>
    internal static async Task<SiteWifiDto> BuildSiteAsync(AppDb db, Site site, DateTimeOffset now, CancellationToken ct)
    {
        var plans = await db.FloorPlans.AsNoTracking().Where(p => p.SiteId == site.Id).OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new FloorPlanDto(p.Id, p.SiteId, p.Name, p.SortOrder, p.Width, p.Height, p.UpdatedAt)).ToListAsync(ct);
        var devices = await db.Devices.AsNoTracking().Include(d => d.State)
            .Where(d => d.SiteId == site.Id && d.Enabled &&
                (d.Category == DeviceCategory.AccessPoint || d.FloorPlanId != null || (d.State != null && d.State.WifiClients != null)))
            .OrderBy(d => d.Name).ToListAsync(ct);
        var aps = devices.Select(d =>
        {
            var fresh = d.State is { WifiClients: not null, WifiAt: { } at } && now - at <= WifiRules.FreshFor;
            int? clients = fresh ? d.State!.WifiClients : null;
            var (warn, full) = WifiRules.Thresholds(d.WifiWarnAbove, d.WifiFullAbove);
            bool? connected = fresh ? d.State!.WifiConnected : null;
            return new WifiApDto(d.Id, d.Name, d.Ip, d.State?.Status ?? DeviceStatus.Unknown, d.FloorPlanId, d.PlanX, d.PlanY,
                clients, connected, d.State?.WifiAt, warn, full, d.WifiWarnAbove is not null,
                clients is { } c && connected != false ? WifiRules.Level(c, warn, full) : null);
        }).ToList();
        var integration = await db.WifiSettings.AsNoTracking().AnyAsync(s => s.Enabled, ct) || aps.Any(a => a.Clients is not null);
        return new SiteWifiDto(site.Id, site.Name, plans, aps, aps.Where(a => a.Connected != false).Sum(a => a.Clients ?? 0), integration);
    }
}

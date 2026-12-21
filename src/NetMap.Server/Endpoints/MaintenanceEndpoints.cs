using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Server.Endpoints;

/// <summary>
/// Janelas de manutenção (<c>/api/maintenance</c>) e garantias/licenças (<c>/api/warranties</c>, <c>/api/licenses</c>).
/// Leitura para qualquer usuário logado; alterações só administrador.
/// </summary>
public static class MaintenanceEndpoints
{
    public sealed record MaintenanceInput(Guid? SiteId, Guid? DeviceId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string? Reason);
    public sealed record MaintenanceDto(Guid Id, Guid? SiteId, Guid? DeviceId, string Target, string? SiteName,
        DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Reason, string? CreatedBy, DateTimeOffset CreatedAt, string State);

    public sealed record LicenseInput(string? Name, string? Vendor, int? Quantity, DateOnly? ExpiresAt, string? Notes);
    public sealed record LicenseDto(Guid Id, string Name, string? Vendor, int? Quantity, DateOnly ExpiresAt, string? Notes, int DaysLeft);
    public sealed record WarrantyDto(Guid DeviceId, string Name, string Ip, Guid SiteId, string SiteName, DeviceCategory Category,
        string? SerialNumber, DateOnly WarrantyUntil, int DaysLeft);

    /// <summary>Encerradas aparecem na lista por 30 dias.</summary>
    public static readonly TimeSpan KeepEnded = TimeSpan.FromDays(30);

    private static Guid Tenant(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(Claims.Tenant)!);
    private static IResult Problem(string message) => Results.BadRequest(new { error = message });

    public static void MapMaintenance(this WebApplication app)
    {
        var read = app.MapGroup("/api").RequireAuthorization();
        var admin = app.MapGroup("/api").RequireAuthorization("admin");

        read.MapGet("/maintenance", async (ClaimsPrincipal u, AppDb db, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var now = DateTimeOffset.UtcNow;
            var since = now - KeepEnded;
            var rows = await db.MaintenanceWindows.AsNoTracking()
                .Where(w => w.TenantId == tenant && w.EndsAt > since).ToListAsync(ct);
            var sites = await db.Sites.AsNoTracking().Where(s => s.TenantId == tenant).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
            var devIds = rows.Where(r => r.DeviceId is not null).Select(r => r.DeviceId!.Value).ToHashSet();
            var devs = await db.Devices.AsNoTracking().Where(d => devIds.Contains(d.Id))
                .ToDictionaryAsync(d => d.Id, d => new { d.Name, d.SiteId }, ct);
            return Results.Ok(rows
                .Select(w => ToDto(w, now, sites, w.DeviceId is { } did && devs.TryGetValue(did, out var d) ? (d.Name, d.SiteId) : null))
                .OrderBy(x => x.State switch { "Active" => 0, "Scheduled" => 1, _ => 2 })
                .ThenBy(x => x.State == "Ended" ? -x.EndsAt.ToUnixTimeSeconds() : x.StartsAt.ToUnixTimeSeconds()).ToList());
        });

        admin.MapPost("/maintenance", async (MaintenanceInput input, ClaimsPrincipal u, AppDb db, StatusBroadcaster b, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var now = DateTimeOffset.UtcNow;
            if ((input.SiteId is null) == (input.DeviceId is null)) return Problem("Escolha uma filial OU um equipamento.");
            if (input.SiteId is { } sid && !await db.Sites.AnyAsync(s => s.Id == sid && s.TenantId == tenant, ct))
                return Problem("Filial não encontrada.");
            if (input.DeviceId is { } did && !await db.Devices.AnyAsync(d => d.Id == did && d.TenantId == tenant, ct))
                return Problem("Equipamento não encontrado.");
            if (MaintenanceRules.Validate(input.StartsAt, input.EndsAt, input.Reason, now) is { } err) return Problem(err);
            var w = new MaintenanceWindow
            {
                TenantId = tenant, SiteId = input.SiteId, DeviceId = input.DeviceId,
                // Início no passado vira "agora" (não silencia retroativamente).
                StartsAt = input.StartsAt < now ? now : input.StartsAt, EndsAt = input.EndsAt,
                Reason = input.Reason!.Trim(), CreatedBy = Cut(u.FindFirstValue(ClaimTypes.Name), 120), CreatedAt = now,
            };
            db.MaintenanceWindows.Add(w);
            await db.SaveChangesAsync(ct);
            b.RequestUpdate(tenant);
            return Results.Ok(new { w.Id });
        });

        // Encerrar agora (ativa) ou excluir (agendada/encerrada). O fim é tratado pelo MaintenanceWatcher.
        admin.MapDelete("/maintenance/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDb db, StatusBroadcaster b, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var w = await db.MaintenanceWindows.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenant, ct);
            if (w is null) return Results.NotFound();
            var now = DateTimeOffset.UtcNow;
            if (MaintenanceRules.IsActive(w.StartsAt, w.EndsAt, now)) w.EndsAt = now;
            else db.MaintenanceWindows.Remove(w);
            await db.SaveChangesAsync(ct);
            b.RequestUpdate(tenant);
            return Results.NoContent();
        });

        // Garantias: equipamentos com data de garantia, do vencimento mais próximo ao mais distante.
        read.MapGet("/warranties", async (ClaimsPrincipal u, AppDb db, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var today = await TodayAsync(db, tenant, ct);
            var rows = await db.Devices.AsNoTracking().Include(d => d.Site)
                .Where(d => d.TenantId == tenant && d.WarrantyUntil != null).OrderBy(d => d.WarrantyUntil).ToListAsync(ct);
            return Results.Ok(rows.Select(d => new WarrantyDto(d.Id, d.Name, d.Ip, d.SiteId, d.Site?.Name ?? "", d.Category,
                d.SerialNumber, d.WarrantyUntil!.Value, ExpiryRules.DaysLeft(d.WarrantyUntil.Value, today))).ToList());
        });

        read.MapGet("/licenses", async (ClaimsPrincipal u, AppDb db, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var today = await TodayAsync(db, tenant, ct);
            var rows = await db.SoftwareLicenses.AsNoTracking().Where(l => l.TenantId == tenant).OrderBy(l => l.ExpiresAt).ToListAsync(ct);
            return Results.Ok(rows.Select(l => ToDto(l, today)).ToList());
        });

        admin.MapPost("/licenses", async (LicenseInput input, ClaimsPrincipal u, AppDb db, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var l = new SoftwareLicense { TenantId = tenant };
            if (Apply(l, input) is { } err) return Problem(err);
            db.SoftwareLicenses.Add(l);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(l, await TodayAsync(db, tenant, ct)));
        });

        admin.MapPut("/licenses/{id:guid}", async (Guid id, LicenseInput input, ClaimsPrincipal u, AppDb db, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var l = await db.SoftwareLicenses.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenant, ct);
            if (l is null) return Results.NotFound();
            if (Apply(l, input) is { } err) return Problem(err);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(l, await TodayAsync(db, tenant, ct)));
        });

        admin.MapDelete("/licenses/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDb db, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var l = await db.SoftwareLicenses.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenant, ct);
            if (l is null) return Results.NotFound();
            db.SoftwareLicenses.Remove(l);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    internal static MaintenanceDto ToDto(MaintenanceWindow w, DateTimeOffset now, IReadOnlyDictionary<Guid, string> sites,
        (string Name, Guid SiteId)? device)
    {
        var siteId = w.SiteId ?? device?.SiteId;
        var siteName = siteId is { } s && sites.TryGetValue(s, out var n) ? n : null;
        var target = w.SiteId is not null ? siteName ?? "(filial removida)" : device?.Name ?? "(equipamento removido)";
        var state = now >= w.EndsAt ? "Ended" : now >= w.StartsAt ? "Active" : "Scheduled";
        return new MaintenanceDto(w.Id, w.SiteId, w.DeviceId, target, siteName, w.StartsAt, w.EndsAt, w.Reason, w.CreatedBy, w.CreatedAt, state);
    }

    private static string? Apply(SoftwareLicense l, LicenseInput i)
    {
        var name = (i.Name ?? "").Trim();
        if (name.Length == 0) return "Informe o nome da licença.";
        if (name.Length > 120) return "Nome muito longo (até 120 caracteres).";
        var vendor = string.IsNullOrWhiteSpace(i.Vendor) ? null : i.Vendor.Trim();
        if (vendor is { Length: > 80 }) return "Fornecedor muito longo (até 80 caracteres).";
        var notes = string.IsNullOrWhiteSpace(i.Notes) ? null : i.Notes.Trim();
        if (notes is { Length: > 500 }) return "Observação muito longa (até 500 caracteres).";
        if (i.Quantity is < 0 or > 1_000_000) return "Quantidade inválida.";
        if (i.ExpiresAt is not { } exp) return "Informe a data de vencimento.";
        if (exp.Year is < 2000 or > 2100) return "Data de vencimento inválida.";
        if (l.ExpiresAt != exp) l.AlertStage = null; // data nova: avisos recomeçam
        (l.Name, l.Vendor, l.Quantity, l.ExpiresAt, l.Notes) = (name, vendor, i.Quantity, exp, notes);
        return null;
    }

    private static LicenseDto ToDto(SoftwareLicense l, DateOnly today) =>
        new(l.Id, l.Name, l.Vendor, l.Quantity, l.ExpiresAt, l.Notes, ExpiryRules.DaysLeft(l.ExpiresAt, today));

    /// <summary>"Hoje" no fuso da empresa (o do SLA).</summary>
    private static async Task<DateOnly> TodayAsync(AppDb db, Guid tenant, CancellationToken ct)
    {
        var zone = await db.SlaSettings.AsNoTracking().Where(s => s.TenantId == tenant).Select(s => s.TimeZoneId).FirstOrDefaultAsync(ct);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
            SlaReportBuilder.ResolveZone(zone ?? new SlaSettings().TimeZoneId)).DateTime);
    }

    private static string? Cut(string? v, int max) => v is null ? null : v.Length <= max ? v : v[..max];
}

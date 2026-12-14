using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;

namespace NetMap.Server.Endpoints;

/// <summary>Menu Relatórios (admin): computadores (agora) e equipamentos, links e ocorrências de um período.</summary>
public static class ReportEndpoints
{
    private static Guid Tenant(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(Claims.Tenant)!);

    public static void MapReports(this WebApplication app)
    {
        var admin = app.MapGroup("/api/reports").RequireAuthorization("admin");

        admin.MapGet("/computers", async (ClaimsPrincipal u, ReportBuilder b, CancellationToken ct) =>
            Results.Ok(await b.ComputersAsync(Tenant(u), DateTimeOffset.UtcNow, ct)));

        admin.MapGet("/devices", (string? from, string? to, ClaimsPrincipal u, ReportBuilder b, AppDb db, CancellationToken ct) =>
            Period(from, to, u, db, ct, (t, f, e, now) => b.DevicesAsync(t, f, e, now, ct)));
        admin.MapGet("/links", (string? from, string? to, ClaimsPrincipal u, ReportBuilder b, AppDb db, CancellationToken ct) =>
            Period(from, to, u, db, ct, (t, f, e, now) => b.LinksAsync(t, f, e, now, ct)));
        admin.MapGet("/outages", (string? from, string? to, ClaimsPrincipal u, ReportBuilder b, AppDb db, CancellationToken ct) =>
            Period(from, to, u, db, ct, (t, f, e, now) => b.OutagesAsync(t, f, e, now, ct)));
    }

    /// <summary>Valida o período (mesmas regras do relatório de SLA, no fuso da empresa) e monta o relatório.</summary>
    private static async Task<IResult> Period<T>(string? from, string? to, ClaimsPrincipal u, AppDb db, CancellationToken ct,
        Func<Guid, DateOnly, DateOnly, DateTimeOffset, Task<T>> build)
    {
        var now = DateTimeOffset.UtcNow;
        var tenant = Tenant(u);
        var tzId = await db.SlaSettings.AsNoTracking().Where(s => s.TenantId == tenant).Select(s => s.TimeZoneId).FirstOrDefaultAsync(ct);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, SlaReportBuilder.ResolveZone(tzId)).DateTime);
        if (SlaEndpoints.ValidatePeriod(from, to, out var f, out var t, today) is { } err)
            return Results.BadRequest(new { error = err });
        return Results.Ok(await build(tenant, f, t, now));
    }
}

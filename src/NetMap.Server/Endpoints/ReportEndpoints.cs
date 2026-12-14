using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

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

        admin.MapGet("/network", async (ClaimsPrincipal u, ReportBuilder b, CancellationToken ct) =>
            Results.Ok(await b.NetworkAsync(Tenant(u), DateTimeOffset.UtcNow, ct)));

        admin.MapGet("/devices", (string? from, string? to, ClaimsPrincipal u, ReportBuilder b, AppDb db, CancellationToken ct) =>
            Period(from, to, u, db, ct, (t, f, e, now) => b.DevicesAsync(t, f, e, now, ct)));
        admin.MapGet("/links", (string? from, string? to, ClaimsPrincipal u, ReportBuilder b, AppDb db, CancellationToken ct) =>
            Period(from, to, u, db, ct, (t, f, e, now) => b.LinksAsync(t, f, e, now, ct)));
        admin.MapGet("/outages", (string? from, string? to, ClaimsPrincipal u, ReportBuilder b, AppDb db, CancellationToken ct) =>
            Period(from, to, u, db, ct, (t, f, e, now) => b.OutagesAsync(t, f, e, now, ct)));
    }

    public sealed record FirmwareInput(string? Match, string? Recommended, string? Notes);

    /// <summary>Versões de firmware recomendadas (Relatórios → Rede → Versões recomendadas).</summary>
    public static void MapFirmware(this WebApplication app)
    {
        var admin = app.MapGroup("/api/firmware").RequireAuthorization("admin");

        admin.MapGet("", async (ClaimsPrincipal u, AppDb db, CancellationToken ct) =>
            Results.Ok(await db.FirmwareBaselines.AsNoTracking().Where(f => f.TenantId == Tenant(u))
                .OrderBy(f => f.Match).Select(f => new { f.Id, f.Match, f.Recommended, f.Notes, f.UpdatedAt }).ToListAsync(ct)));

        admin.MapPost("", async (FirmwareInput input, ClaimsPrincipal u, AppDb db, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            if (Validate(input, out var match, out var rec, out var notes) is { } err) return Results.BadRequest(new { error = err });
            if (await db.FirmwareBaselines.AnyAsync(f => f.TenantId == tenant && f.Match.ToLower() == match.ToLower(), ct))
                return Results.Conflict(new { error = "Já existe uma versão recomendada para esse modelo." });
            var f = new FirmwareBaseline { TenantId = tenant, Match = match, Recommended = rec, Notes = notes, UpdatedAt = DateTimeOffset.UtcNow };
            db.FirmwareBaselines.Add(f);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { f.Id, f.Match, f.Recommended, f.Notes, f.UpdatedAt });
        });

        admin.MapPut("/{id:guid}", async (Guid id, FirmwareInput input, ClaimsPrincipal u, AppDb db, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var f = await db.FirmwareBaselines.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenant, ct);
            if (f is null) return Results.NotFound();
            if (Validate(input, out var match, out var rec, out var notes) is { } err) return Results.BadRequest(new { error = err });
            if (await db.FirmwareBaselines.AnyAsync(x => x.TenantId == tenant && x.Id != id && x.Match.ToLower() == match.ToLower(), ct))
                return Results.Conflict(new { error = "Já existe uma versão recomendada para esse modelo." });
            (f.Match, f.Recommended, f.Notes, f.UpdatedAt) = (match, rec, notes, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { f.Id, f.Match, f.Recommended, f.Notes, f.UpdatedAt });
        });

        admin.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDb db, CancellationToken ct) =>
        {
            var tenant = Tenant(u);
            var f = await db.FirmwareBaselines.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenant, ct);
            if (f is null) return Results.NotFound();
            db.FirmwareBaselines.Remove(f);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static string? Validate(FirmwareInput input, out string match, out string recommended, out string? notes)
    {
        match = (input.Match ?? "").Trim();
        recommended = (input.Recommended ?? "").Trim();
        notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        if (match.Length < 2) return "Informe o modelo (ou parte do nome) com pelo menos 2 letras.";
        if (match.Length > 120) return "Modelo muito longo (até 120 caracteres).";
        if (recommended.Length == 0) return "Informe a versão recomendada.";
        if (recommended.Length > 120) return "Versão muito longa (até 120 caracteres).";
        if (notes is { Length: > 500 }) return "Observação muito longa (até 500 caracteres).";
        return null;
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

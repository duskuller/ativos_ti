using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Server.Endpoints;

/// <summary>
/// Coletor de SO e atualizações pendentes (script em cada PC). O envio usa a chave do coletor (X-Collector-Key),
/// separada da chave do agente: ela só grava o inventário da própria máquina.
/// </summary>
public static class InventoryEndpoints
{
    public const string ReportPath = "/api/inventory/report";

    public sealed record InventoryView(Guid Id, Guid? DeviceId, string? DeviceName, string? SiteName, string Hostname,
        string? Domain, string[] Ips, InventorySummary Summary, InventoryDetail Detail, string? CollectorVersion);

    public sealed record UnlinkedMachine(Guid Id, string Hostname, string? Domain, string[] Ips, string? Os,
        int Pending, DateTimeOffset CollectedAt);

    public sealed record CollectorStatus(bool Configured, string? KeyPrefix, DateTimeOffset? KeyCreatedAt, string ServerUrl,
        int Machines, int Last24h, int Unlinked);

    private static Guid Tenant(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(Claims.Tenant)!);

    public static void MapInventory(this WebApplication app)
    {
        // ---------- Envio do coletor (sem login; chave no cabeçalho) ----------
        app.MapPost(ReportPath, async (HttpContext http, AppDb db, NotificationQueue notifications, CancellationToken ct) =>
        {
            var key = http.Request.Headers["X-Collector-Key"].ToString();
            if (string.IsNullOrWhiteSpace(key) || key.Length > 200) return Results.Unauthorized();
            var hash = Keys.Hash(key.Trim());
            var tenantId = await db.Tenants.Where(t => t.CollectorKeyHash == hash).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
            if (tenantId is null) return Results.Unauthorized();
            http.Items[Claims.Tenant] = tenantId.Value; // filtros por empresa a partir daqui

            if (http.Request.ContentLength > InventoryService.MaxBodyBytes)
                return Results.Json(new { error = "Envio grande demais." }, statusCode: 413);
            InventoryReport? report;
            try { report = await http.Request.ReadFromJsonAsync<InventoryReport>(JsonDefaults.Options, ct); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or BadHttpRequestException)
            { return Results.BadRequest(new { error = "JSON inválido." }); }
            if (report is null) return Results.BadRequest(new { error = "Envio vazio." });
            if (InventoryService.ValidateHost(report.Hostname) is { } err) return Results.BadRequest(new { error = err });

            var row = await InventoryService.IngestAsync(db, tenantId.Value, report, DateTimeOffset.UtcNow, ct, notifications);
            return Results.Ok(new { linked = row.DeviceId is not null, pending = row.PendingCount });
        }).RequireRateLimiting("collector");

        var admin = app.MapGroup("/api").RequireAuthorization("admin");

        // ---------- Detalhe de um equipamento ----------
        admin.MapGet("/devices/{id:guid}/inventory", async (Guid id, AppDb db) =>
        {
            var d = await db.Devices.AsNoTracking().Include(x => x.Site).FirstOrDefaultAsync(x => x.Id == id);
            if (d is null) return Results.NotFound(new { error = "Equipamento não encontrado." });
            var m = await db.MachineInventories.AsNoTracking().Where(x => x.DeviceId == id)
                .OrderByDescending(x => x.CollectedAt).FirstOrDefaultAsync();
            if (m is null) return Results.NotFound(new { error = "Este equipamento ainda não enviou dados do coletor.", deviceName = d.Name });
            return Results.Ok(View(m, d.Name, d.Site?.Name));
        });

        // ---------- Máquinas que enviam dados mas não estão cadastradas ----------
        admin.MapGet("/inventory/unlinked", async (AppDb db, ClaimsPrincipal u) =>
        {
            await InventoryService.RelinkAsync(db, Tenant(u));
            return (await db.MachineInventories.AsNoTracking().Where(m => m.DeviceId == null)
                    .OrderBy(m => m.Hostname).ToListAsync())
                .Select(m => new UnlinkedMachine(m.Id, m.Hostname, m.Domain, m.Ips, m.OsLabel, m.PendingCount, m.CollectedAt));
        });

        admin.MapDelete("/inventory/{id:guid}", async (Guid id, AppDb db) =>
        {
            var m = await db.MachineInventories.FirstOrDefaultAsync(x => x.Id == id);
            if (m is null) return Results.NotFound(new { error = "Máquina não encontrada." });
            db.MachineInventories.Remove(m);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // ---------- Configurações → Coletor de atualizações ----------
        admin.MapGet("/collector", async (AppDb db, ClaimsPrincipal u, HttpContext http, IConfiguration config) =>
        {
            var t = await db.Tenants.AsNoTracking().FirstAsync(x => x.Id == Tenant(u));
            var since = DateTimeOffset.UtcNow.AddHours(-24);
            var all = db.MachineInventories.AsNoTracking();
            return new CollectorStatus(t.CollectorKeyHash is not null, t.CollectorKeyPrefix, t.CollectorKeyCreatedAt,
                ServerUrl(http, config), await all.CountAsync(), await all.CountAsync(m => m.CollectedAt >= since),
                await all.CountAsync(m => m.DeviceId == null));
        });

        // Gera (ou troca) a chave. A antiga deixa de valer na hora: os PCs precisam do script reinstalado com a nova.
        admin.MapPost("/collector/key", async (AppDb db, ClaimsPrincipal u) =>
        {
            var t = await db.Tenants.FirstAsync(x => x.Id == Tenant(u));
            var key = Keys.NewCollectorKey();
            t.CollectorKeyHash = Keys.Hash(key);
            t.CollectorKeyPrefix = key[..8];
            t.CollectorKeyCreatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(new { key });
        });
    }

    internal static InventoryView View(MachineInventory m, string? deviceName, string? siteName) =>
        new(m.Id, m.DeviceId, deviceName, siteName, m.Hostname, m.Domain, m.Ips,
            InventoryService.Summary(m, DateTimeOffset.UtcNow), InventoryService.ReadDetail(m), m.CollectorVersion);

    private static string ServerUrl(HttpContext http, IConfiguration config)
    {
        var configured = config["App:PublicUrl"];
        return string.IsNullOrWhiteSpace(configured)
            ? $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}"
            : configured.TrimEnd('/');
    }
}

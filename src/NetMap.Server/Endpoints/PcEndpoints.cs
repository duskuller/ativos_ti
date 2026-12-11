using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Server.Endpoints;

/// <summary>
/// Configurações → Computadores (GPO): uma chave e um script (instalar-pc.ps1) para coletor + acesso remoto.
/// </summary>
public static class PcEndpoints
{
    public sealed record PcStatus(bool Configured, string? KeyPrefix, DateTimeOffset? KeyCreatedAt, string ServerUrl,
        bool OldKeys, int Computers, int Collecting, int CollectorUnlinked, bool RemoteEnabled, int RemoteInstalled, int RemoteOnline);

    private static readonly DeviceCategory[] ComputerCategories = [DeviceCategory.Desktop, DeviceCategory.Notebook, DeviceCategory.Server];
    private static Guid Tenant(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(Claims.Tenant)!);

    public static void MapPcs(this WebApplication app)
    {
        var admin = app.MapGroup("/api/pcs").RequireAuthorization("admin");

        admin.MapGet("", async (AppDb db, ClaimsPrincipal u, HttpContext http, IConfiguration config, RemoteOptions remote) =>
        {
            var t = await db.Tenants.AsNoTracking().FirstAsync(x => x.Id == Tenant(u));
            var configured = PcKeys.IsUnified(t.CollectorKeyPrefix) && t.CollectorKeyHash == t.RemoteKeyHash;
            var since = DateTimeOffset.UtcNow.AddHours(-24);
            var inv = db.MachineInventories.AsNoTracking();
            var nodes = db.RemoteNodes.AsNoTracking();
            var serverUrl = string.IsNullOrWhiteSpace(config["App:PublicUrl"])
                ? $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}" : config["App:PublicUrl"]!.TrimEnd('/');
            return new PcStatus(configured, configured ? t.CollectorKeyPrefix : null, configured ? t.CollectorKeyCreatedAt : null,
                serverUrl, !configured && (t.CollectorKeyHash is not null || t.RemoteKeyHash is not null),
                await db.Devices.CountAsync(d => ComputerCategories.Contains(d.Category)),
                await inv.CountAsync(m => m.CollectedAt >= since), await inv.CountAsync(m => m.DeviceId == null),
                remote.IsUsable(out _),
                await nodes.Where(n => n.DeviceId != null).Select(n => n.DeviceId).Distinct().CountAsync(),
                await nodes.Where(n => n.DeviceId != null && n.Online).Select(n => n.DeviceId).Distinct().CountAsync());
        });

        // Gera (ou troca) a chave única. As anteriores (inclusive atc_/atr_) deixam de valer na hora.
        admin.MapPost("/key", async (AppDb db, ClaimsPrincipal u) =>
        {
            var t = await db.Tenants.FirstAsync(x => x.Id == Tenant(u));
            var key = PcKeys.Issue(t, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync();
            return Results.Ok(new { key });
        });
    }
}

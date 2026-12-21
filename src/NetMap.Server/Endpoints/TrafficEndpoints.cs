using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Server.Endpoints;

/// <summary>Velocidade dos links: gráfico de tráfego (<c>/api/devices/{id}/traffic</c>) e lista de portas lida por SNMP
/// (<c>/api/devices/{id}/interfaces</c>, para escolher a porta do link no cadastro).</summary>
public static class TrafficEndpoints
{
    public sealed record TrafficPoint(DateTimeOffset At, double InMbps, double OutMbps, double InMaxMbps, double OutMaxMbps);
    public sealed record TrafficDto(Guid DeviceId, string Name, int? BandwidthMbps, double? InMbps, double? OutMbps,
        DateTimeOffset? At, bool Full, IReadOnlyList<TrafficPoint> Points, bool Configured);
    public sealed record InterfacesDto(DateTimeOffset? ReadAt, IReadOnlyList<NetInterface> Interfaces);

    public static void MapTraffic(this WebApplication app)
    {
        var read = app.MapGroup("/api").RequireAuthorization();

        read.MapGet("/devices/{id:guid}/traffic", async (Guid id, int? hours, AppDb db, CancellationToken ct) =>
        {
            var d = await db.Devices.AsNoTracking().Include(x => x.State).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (d is null) return Results.NotFound();
            var now = DateTimeOffset.UtcNow;
            var h = Math.Clamp(hours ?? 24, 1, 24 * 31);
            var from = now.AddHours(-h);
            var rows = await db.LinkTrafficSamples.AsNoTracking()
                .Where(x => x.DeviceId == id && x.BucketStart >= from).OrderBy(x => x.BucketStart).ToListAsync(ct);
            // Períodos longos: junta em blocos maiores (no máximo ~300 pontos no gráfico).
            var step = TimeSpan.FromMinutes(Math.Max(5, Math.Ceiling(h * 60 / 300.0 / 5) * 5));
            var points = rows.GroupBy(x => new DateTimeOffset(x.BucketStart.UtcTicks - x.BucketStart.UtcTicks % step.Ticks, TimeSpan.Zero))
                .Select(g => new TrafficPoint(g.Key,
                    Math.Round(g.Sum(x => x.InAvg * x.Samples) / Math.Max(1, g.Sum(x => x.Samples)), 2),
                    Math.Round(g.Sum(x => x.OutAvg * x.Samples) / Math.Max(1, g.Sum(x => x.Samples)), 2),
                    g.Max(x => x.InMax), g.Max(x => x.OutMax)))
                .ToList();
            var fresh = LinkTrafficRecorder.IsFresh(d.State, now);
            return Results.Ok(new TrafficDto(d.Id, d.Name, d.BandwidthMbps,
                fresh ? d.State!.TrafficInMbps : null, fresh ? d.State!.TrafficOutMbps : null, d.State?.TrafficAt,
                d.State?.TrafficFull ?? false, points, d.IsLink && !string.IsNullOrWhiteSpace(d.TrafficInterface)));
        });

        read.MapGet("/devices/{id:guid}/interfaces", async (Guid id, AppDb db, CancellationToken ct) =>
        {
            var d = await db.Devices.AsNoTracking().Include(x => x.State).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (d is null) return Results.NotFound();
            return Results.Ok(new InterfacesDto(d.State?.InterfacesAt, LinkTrafficRecorder.Interfaces(d.State)));
        });
    }
}

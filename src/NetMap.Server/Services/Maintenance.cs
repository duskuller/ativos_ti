using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>
/// Janelas de manutenção ATIVAS de uma empresa num instante. Equipamento em manutenção = janela do próprio
/// equipamento ou da filial dele. Usado pela ingestão (não avisa), pelo SLA (não abre incidente) e pelo painel.
/// </summary>
public sealed class MaintenanceScope
{
    private readonly Dictionary<Guid, DateTimeOffset> _sites;
    private readonly Dictionary<Guid, DateTimeOffset> _devices;

    public static readonly MaintenanceScope None = new([]);

    public MaintenanceScope(IEnumerable<MaintenanceWindow> active)
    {
        _sites = [];
        _devices = [];
        foreach (var w in active)
        {
            if (w.SiteId is { } s) _sites[s] = _sites.TryGetValue(s, out var e) && e > w.EndsAt ? e : w.EndsAt;
            if (w.DeviceId is { } d) _devices[d] = _devices.TryGetValue(d, out var e) && e > w.EndsAt ? e : w.EndsAt;
        }
    }

    public bool IsEmpty => _sites.Count == 0 && _devices.Count == 0;

    public static async Task<MaintenanceScope> LoadAsync(AppDb db, Guid tenantId, DateTimeOffset now, CancellationToken ct = default)
    {
        var active = await db.MaintenanceWindows.AsNoTracking()
            .Where(w => w.TenantId == tenantId && w.StartsAt <= now && w.EndsAt > now).ToListAsync(ct);
        return active.Count == 0 ? None : new MaintenanceScope(active);
    }

    /// <summary>A filial inteira está em manutenção (até quando).</summary>
    public DateTimeOffset? SiteUntil(Guid siteId) => _sites.TryGetValue(siteId, out var e) ? e : null;

    /// <summary>O equipamento está em manutenção (dele ou da filial) e até quando.</summary>
    public DateTimeOffset? DeviceUntil(Device d)
    {
        var own = _devices.TryGetValue(d.Id, out var e) ? e : (DateTimeOffset?)null;
        var site = SiteUntil(d.SiteId);
        return own is null ? site : site is null ? own : (own > site ? own : site);
    }

    public bool Covers(Device d) => DeviceUntil(d) is not null;
    public bool CoversSite(Guid siteId) => _sites.ContainsKey(siteId);
}

/// <summary>
/// Trata o FIM das janelas de manutenção: equipamento que continua fora (ou com problema) depois da manutenção
/// ganha aviso ("continua fora após a manutenção") e incidente de SLA, como se tivesse caído agora — durante a
/// janela a queda foi silenciada e não aparece mais como mudança de estado.
/// Roda sem filtro de empresa e trata cada empresa separadamente.
/// </summary>
public sealed class MaintenanceCloser(AppDb db, SlaTracker sla, NotificationQueue notifications, StatusBroadcaster broadcaster)
{
    public async Task<int> RunAsync(DateTimeOffset now, CancellationToken ct)
    {
        var ended = await db.MaintenanceWindows.Where(w => !w.EndProcessed && w.EndsAt <= now).ToListAsync(ct);
        var reported = 0;
        foreach (var g in ended.GroupBy(w => w.TenantId))
        {
            var tenantId = g.Key;
            var siteIds = g.Where(w => w.SiteId is not null).Select(w => w.SiteId!.Value).ToHashSet();
            var deviceIds = g.Where(w => w.DeviceId is not null).Select(w => w.DeviceId!.Value).ToHashSet();
            var devices = await db.Devices.Include(d => d.State).Include(d => d.Site)
                .Where(d => d.TenantId == tenantId && d.Enabled && (siteIds.Contains(d.SiteId) || deviceIds.Contains(d.Id)))
                .ToListAsync(ct);
            var scope = await MonitoringScope.LoadAsync(db, tenantId, ct);
            var stillActive = await MaintenanceScope.LoadAsync(db, tenantId, now, ct);
            var links = await SiteLinks.LoadAsync(db, tenantId, devices.Select(d => d.SiteId).Distinct(), scope, ct);

            var bad = devices.Where(d => scope.IsMonitored(d) && !stillActive.Covers(d)
                    && d.State?.Status is DeviceStatus.Down or DeviceStatus.Degraded
                    && (links.IsLink(d.Id) || !d.MayBeOff)).ToList();
            if (bad.Count > 0)
            {
                // Old = Up: para o SLA é uma queda nova agora (abre incidente; a filial sem link continua coberta pelo link).
                await sla.ApplyAsync(tenantId,
                    bad.Select(d => new SlaChange(d, DeviceStatus.Up, d.State!.Status, links.LinksOf(d.SiteId).Any(l => l.Id == d.Id))).ToList(),
                    now, ct, scope, links, stillActive);
                foreach (var d in bad)
                {
                    var isLink = links.IsLink(d.Id);
                    var down = d.State!.Status == DeviceStatus.Down;
                    var level = !down ? AlertLevel.Warning : isLink || d.IsCritical ? AlertLevel.Critical : AlertLevel.High;
                    var siteName = d.Site?.Name ?? "?";
                    notifications.Enqueue(new NotifyEvent(tenantId, down ? NotifyKind.DeviceDown : NotifyKind.DeviceDegraded, siteName,
                        down ? $"Continua fora após a manutenção – {d.Name}" : $"Com problema após a manutenção – {d.Name}",
                        $"{siteName} · {d.Name} ({d.Ip}). {d.State.Reason}".Trim(), now, d.Id.ToString(), d.SiteId, level));
                    reported++;
                }
            }
            foreach (var w in g) w.EndProcessed = true;
            await db.SaveChangesAsync(ct);
            broadcaster.RequestUpdate(tenantId);
        }
        return reported;
    }
}

/// <summary>A cada minuto trata as janelas de manutenção que terminaram.</summary>
public sealed class MaintenanceWatcher(IServiceScopeFactory scopes, ILogger<MaintenanceWatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<MaintenanceCloser>().RunAsync(DateTimeOffset.UtcNow, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Falha ao encerrar janelas de manutenção");
            }
        }
    }
}

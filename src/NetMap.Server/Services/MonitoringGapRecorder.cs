using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

/// <summary>
/// Registra os períodos em que a empresa ficou sem nenhum agente online (o relógio do SLA pausa).
/// Usado pelo vigia (abre) e pelo /api/agent/report (fecha). Sempre filtra pela empresa de forma
/// explícita, porque o vigia roda sem contexto de empresa (sem filtro global).
/// </summary>
public static class MonitoringGapRecorder
{
    /// <summary>
    /// Abre um intervalo se a empresa já teve agente, nenhum está online (MarkedOffline = false e
    /// LastSeen != null) e não há intervalo aberto. Chamar DEPOIS de salvar o MarkedOffline do agente.
    /// </summary>
    public static async Task OpenIfNeededAsync(AppDb db, Guid tenantId, DateTimeOffset startedAt, CancellationToken ct)
    {
        var agents = db.Agents.IgnoreQueryFilters().Where(a => a.TenantId == tenantId);
        if (!await agents.AnyAsync(ct)) return;
        if (await agents.AnyAsync(a => !a.MarkedOffline && a.LastSeen != null, ct)) return;
        var gaps = db.MonitoringGaps.IgnoreQueryFilters().Where(g => g.TenantId == tenantId);
        if (await gaps.AnyAsync(g => g.EndedAt == null, ct)) return;
        db.MonitoringGaps.Add(new MonitoringGap { TenantId = tenantId, StartedAt = startedAt });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Fecha o(s) intervalo(s) aberto(s) da empresa (um agente voltou).</summary>
    public static async Task CloseAsync(AppDb db, Guid tenantId, DateTimeOffset now, CancellationToken ct)
    {
        var open = await db.MonitoringGaps.IgnoreQueryFilters()
            .Where(g => g.TenantId == tenantId && g.EndedAt == null).ToListAsync(ct);
        if (open.Count == 0) return;
        foreach (var g in open) g.EndedAt = now < g.StartedAt ? g.StartedAt : now;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Auto-correção (chamada a cada ciclo do vigia): para cada empresa com agente, abre o intervalo se
    /// ninguém está online e não há intervalo aberto (início = último sinal mais recente), ou fecha se
    /// algum agente está online e há intervalo aberto. Cada empresa tem seu próprio try/catch.
    /// </summary>
    public static async Task ReconcileAsync(AppDb db, DateTimeOffset now, CancellationToken ct, ILogger? log = null)
    {
        var tenants = (await db.Agents.IgnoreQueryFilters()
                .Select(a => new { a.TenantId, Online = !a.MarkedOffline && a.LastSeen != null, a.LastSeen })
                .ToListAsync(ct))
            .GroupBy(a => a.TenantId)
            .Select(g => (Tenant: g.Key, Online: g.Any(a => a.Online), Last: g.Max(a => a.LastSeen)))
            .ToList();
        var withOpen = (await db.MonitoringGaps.IgnoreQueryFilters().Where(g => g.EndedAt == null)
            .Select(g => g.TenantId).Distinct().ToListAsync(ct)).ToHashSet();

        foreach (var (tenant, online, last) in tenants)
        {
            try
            {
                if (online && withOpen.Contains(tenant)) await CloseAsync(db, tenant, now, ct);
                else if (!online && !withOpen.Contains(tenant) && last is { } start)
                    await OpenIfNeededAsync(db, tenant, start, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                log?.LogError(ex, "Falha ao conciliar intervalos sem monitoramento da empresa {Tenant}", tenant);
            }
        }
    }
}

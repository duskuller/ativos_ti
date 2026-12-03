using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

/// <summary>
/// Cancela (grava State = Canceled e EndedAt = agora) os incidentes abertos cujo equipamento foi excluído,
/// desativado ou deixou de ser monitorado ("O que monitorar"). Gravado no banco, e não decidido na leitura, para
/// que um mês fechado não mude depois (e reativar o equipamento não ressuscite incidentes antigos).
/// Chamado pelo vigia a cada ciclo e logo depois das mudanças de cadastro/escopo na tela.
/// Sempre filtra pela empresa recebida (o vigia roda sem filtro global).
/// </summary>
public static class SlaCancellation
{
    /// <summary>Cancela os órfãos da empresa e salva. Retorna quantos foram cancelados.</summary>
    public static async Task<int> CancelOrphansAsync(AppDb db, Guid tenantId, DateTimeOffset now, CancellationToken ct = default)
    {
        now = now.ToUniversalTime();
        var open = await db.SlaIncidents
            .Where(i => i.TenantId == tenantId && i.State == SlaIncidentState.Open).ToListAsync(ct);
        if (open.Count == 0) return 0;

        var deviceIds = open.Select(i => i.DeviceId).Distinct().ToList();
        var devices = await db.Devices.AsNoTracking()
            .Where(d => d.TenantId == tenantId && deviceIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        var scope = await MonitoringScope.LoadAsync(db, tenantId, ct);

        var n = 0;
        foreach (var i in open)
        {
            if (devices.TryGetValue(i.DeviceId, out var d) && scope.IsMonitored(d)) continue;
            i.State = SlaIncidentState.Canceled;
            i.EndedAt = now < i.StartedAt ? i.StartedAt : now;
            n++;
        }
        if (n > 0) await db.SaveChangesAsync(ct);
        return n;
    }

    /// <summary>
    /// Conciliação do vigia: para cada empresa com incidente aberto, cancela os órfãos. Cada empresa tem seu
    /// próprio try/catch (uma falha não impede as outras).
    /// </summary>
    public static async Task ReconcileAsync(AppDb db, DateTimeOffset now, CancellationToken ct, ILogger? log = null)
    {
        var tenants = await db.SlaIncidents.IgnoreQueryFilters().Where(i => i.State == SlaIncidentState.Open)
            .Select(i => i.TenantId).Distinct().ToListAsync(ct);
        foreach (var tenant in tenants)
        {
            try { await CancelOrphansAsync(db, tenant, now, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                log?.LogError(ex, "SLA: falha ao cancelar incidentes órfãos da empresa {Tenant}", tenant);
            }
        }
    }
}

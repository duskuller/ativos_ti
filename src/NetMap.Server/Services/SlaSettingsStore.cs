using Microsoft.EntityFrameworkCore;
using Npgsql;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

/// <summary>Acesso à configuração de SLA da empresa; criar a linha é o que dá início à medição.</summary>
public static class SlaSettingsStore
{
    public static async Task<SlaSettings> GetOrCreateAsync(AppDb db, Guid tenantId, DateTimeOffset now, CancellationToken ct)
    {
        var s = await db.SlaSettings.FirstOrDefaultAsync(x => x.TenantId == tenantId, ct);
        if (s is not null) return s;
        s = new SlaSettings { TenantId = tenantId, MeasuredSince = now };
        db.SlaSettings.Add(s);
        try
        {
            await db.SaveChangesAsync(ct);
            return s;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Outra requisição criou a linha primeiro: descarta a nossa e devolve a vencedora.
            db.Entry(s).State = EntityState.Detached;
            return await db.SlaSettings.FirstAsync(x => x.TenantId == tenantId, ct);
        }
    }
}

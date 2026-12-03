using Microsoft.EntityFrameworkCore;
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
        await db.SaveChangesAsync(ct);
        return s;
    }
}

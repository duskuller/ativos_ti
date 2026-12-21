using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>
/// Avisa (e-mail/Teams/Telegram, nível Atenção; vencida = Alto) quando a garantia de um equipamento ou uma licença
/// chega a 60, 30 e 7 dias do vencimento e no dia (ou já vencida). Cada marco avisa uma vez (fica gravado no item).
/// Roda sem filtro de empresa: cada aviso leva a empresa do próprio item.
/// </summary>
public sealed class ExpiryChecker(AppDb db, NotificationQueue queue)
{
    /// <summary>Verifica tudo e devolve quantos avisos entraram na fila.</summary>
    public async Task<int> RunAsync(DateTimeOffset nowUtc, CancellationToken ct)
    {
        // "Hoje" no fuso de cada empresa (o mesmo do SLA); sem configuração, o fuso padrão do SLA.
        var zones = await db.SlaSettings.AsNoTracking().ToDictionaryAsync(s => s.TenantId, s => s.TimeZoneId, ct);
        DateOnly Today(Guid tenantId) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc,
            SlaReportBuilder.ResolveZone(zones.GetValueOrDefault(tenantId) ?? new SlaSettings().TimeZoneId)).DateTime);
        // Folga de 1 dia por causa dos fusos; o marco exato é decidido por empresa abaixo.
        var horizon = DateOnly.FromDateTime(nowUtc.UtcDateTime).AddDays(ExpiryRules.Stages[0] + 1);
        var sent = 0;

        var devices = await db.Devices.Include(d => d.Site)
            .Where(d => d.WarrantyUntil != null && d.WarrantyUntil <= horizon).ToListAsync(ct);
        foreach (var d in devices)
        {
            var days = ExpiryRules.DaysLeft(d.WarrantyUntil!.Value, Today(d.TenantId));
            var stage = ExpiryRules.Stage(days);
            if (!ExpiryRules.ShouldAlert(stage, d.WarrantyAlertStage)) continue;
            d.WarrantyAlertStage = stage;
            var serial = string.IsNullOrWhiteSpace(d.SerialNumber) ? "" : $" · nº de série {d.SerialNumber}";
            queue.Enqueue(new NotifyEvent(d.TenantId, NotifyKind.Expiring, d.Site?.Name ?? "",
                $"Garantia {ExpiryRules.Describe(days)} – {d.Name}",
                $"Garantia do equipamento {d.Name} ({d.Ip}){serial} até {Br(d.WarrantyUntil.Value)}.",
                nowUtc, $"warranty:{d.Id}", d.SiteId, days < 0 ? AlertLevel.High : AlertLevel.Warning));
            sent++;
        }

        var licenses = await db.SoftwareLicenses.Where(l => l.ExpiresAt <= horizon).ToListAsync(ct);
        foreach (var l in licenses)
        {
            var days = ExpiryRules.DaysLeft(l.ExpiresAt, Today(l.TenantId));
            var stage = ExpiryRules.Stage(days);
            if (!ExpiryRules.ShouldAlert(stage, l.AlertStage)) continue;
            l.AlertStage = stage;
            var qty = l.Quantity is { } q ? $" · {q} licença(s)" : "";
            var vendor = string.IsNullOrWhiteSpace(l.Vendor) ? "" : $" ({l.Vendor})";
            queue.Enqueue(new NotifyEvent(l.TenantId, NotifyKind.Expiring, "Licenças",
                $"Licença {ExpiryRules.Describe(days)} – {l.Name}",
                $"Licença {l.Name}{vendor}{qty} vence em {Br(l.ExpiresAt)}.",
                nowUtc, $"license:{l.Id}", null, days < 0 ? AlertLevel.High : AlertLevel.Warning));
            sent++;
        }

        if (sent > 0) await db.SaveChangesAsync(ct);
        return sent;
    }

    private static string Br(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}

/// <summary>Roda o <see cref="ExpiryChecker"/> a cada hora (e logo ao iniciar).</summary>
public sealed class ExpiryWatcher(IServiceScopeFactory scopes, ILogger<ExpiryWatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(1), ct); } catch (OperationCanceledException) { return; }
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ExpiryChecker>().RunAsync(DateTimeOffset.UtcNow, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Falha ao verificar vencimentos de garantias e licenças");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}

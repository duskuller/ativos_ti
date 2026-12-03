using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

public static class SlaMonthlySchedule
{
    /// <summary>
    /// Devido no dia 1º às 08:00 (fuso da empresa) ou depois, e em qualquer dia seguinte do mês enquanto o mês
    /// anterior não tiver sido enviado. <paramref name="monthToSend"/> = mês anterior, "yyyy-MM".
    /// </summary>
    public static bool IsDue(DateTimeOffset nowUtc, string timeZoneId, string? lastReportMonth, out string monthToSend)
    {
        var local = TimeZoneInfo.ConvertTime(nowUtc, SlaReportBuilder.ResolveZone(timeZoneId));
        var prev = new DateOnly(local.Year, local.Month, 1).AddMonths(-1);
        monthToSend = prev.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        if (lastReportMonth is not null && string.CompareOrdinal(lastReportMonth, monthToSend) >= 0) return false;
        return local.Day > 1 || local.TimeOfDay >= TimeSpan.FromHours(8);
    }

    /// <summary>O mês ("yyyy-MM") terminou antes do início da medição? Então não há o que relatar.</summary>
    public static bool EndsBeforeMeasurement(string month, DateTimeOffset measuredSince, string timeZoneId)
    {
        var first = DateOnly.ParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var end = SlaReportBuilder.StartOfDay(first.AddMonths(1), SlaReportBuilder.ResolveZone(timeZoneId));
        return end <= measuredSince;
    }
}

/// <summary>A cada 15 min envia o relatório do mês anterior às empresas com envio mensal ligado.</summary>
public sealed class SlaMonthlyReporter(IServiceScopeFactory scopes, EmailSender email, IConfiguration config,
    ILogger<SlaMonthlyReporter> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do
        {
            await RunOnceAsync(DateTimeOffset.UtcNow, ct);
        } while (await timer.WaitForNextTickAsync(ct));
    }

    public async Task RunOnceAsync(DateTimeOffset now, CancellationToken ct)
    {
        List<Guid> tenants;
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            // Única consulta entre empresas: só lista quem tem o envio ligado; o resto é por empresa.
            tenants = await db.SlaSettings.IgnoreQueryFilters().AsNoTracking()
                .Where(s => s.ReportEnabled && s.ReportRecipients != null && s.ReportRecipients != "")
                .Select(s => s.TenantId).ToListAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "SLA: falha ao listar empresas para o relatório mensal");
            return;
        }

        foreach (var tenantId in tenants)
        {
            try { await SendForTenantAsync(tenantId, now, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "SLA: falha ao enviar o relatório mensal da empresa {TenantId}; nova tentativa no próximo ciclo", tenantId);
            }
        }
    }

    private async Task SendForTenantAsync(Guid tenantId, DateTimeOffset now, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var s = await db.SlaSettings.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.TenantId == tenantId, ct);
        if (s is null || !s.ReportEnabled || string.IsNullOrWhiteSpace(s.ReportRecipients)) return;
        if (!SlaMonthlySchedule.IsDue(now, s.TimeZoneId, s.LastReportMonth, out var month)) return;

        // Mês inteiro antes do início da medição: nada medido, então não manda "nenhum incidente" — só marca como feito.
        if (SlaMonthlySchedule.EndsBeforeMeasurement(month, s.MeasuredSince, s.TimeZoneId))
        {
            s.LastReportMonth = month;
            await db.SaveChangesAsync(ct);
            log.LogInformation("SLA: relatório de {Month} pulado (antes do início da medição; empresa {TenantId})", month, tenantId);
            return;
        }

        var first = DateOnly.ParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var last = first.AddMonths(1).AddDays(-1);
        var builder = scope.ServiceProvider.GetRequiredService<SlaReportBuilder>();
        var report = await builder.BuildAsync(tenantId, first, last, now, ct);
        var (subject, html, text) = SlaReportEmail.Render(report, config["App:PublicUrl"]);
        await email.SendHtmlAsync(await email.ResolveAsync(tenantId, ct), s.ReportRecipients, "[Ativos TI] " + subject, html, text, ct);

        // Só marca como enviado depois do sucesso.
        s.LastReportMonth = month;
        await db.SaveChangesAsync(ct);
        log.LogInformation("SLA: relatório de {Month} enviado (empresa {TenantId})", month, tenantId);
    }
}

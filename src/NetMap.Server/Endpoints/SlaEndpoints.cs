using System.Globalization;
using System.Security.Claims;
using NetMap.Server.Data;
using NetMap.Server.Services;

namespace NetMap.Server.Endpoints;

/// <summary>SLA de incidentes: relatório por período (qualquer usuário logado) e configurações (admin).</summary>
public static class SlaEndpoints
{
    /// <summary>
    /// Campos editáveis de <see cref="SlaSettings"/>; MeasuredSince é só leitura (ignorado no PUT).
    /// OnTimeTargetPercent ausente no PUT (tela antiga em cache) = mantém o valor gravado.
    /// </summary>
    public sealed record SlaSettingsDto(
        int CriticalMinutes, int HighMinutes, int WarningMinutes, bool BusinessHoursOnly, string BusinessStart,
        string BusinessEnd, int[]? BusinessDays, string TimeZoneId, double AvailabilityTargetPercent, bool ReportEnabled,
        string? ReportRecipients, bool ShowOnTv, DateTimeOffset? MeasuredSince = null, double? OnTimeTargetPercent = null);

    public sealed record SendReportInput(string? From, string? To);

    public const int MaxTargetMinutes = 43200; // 30 dias
    public const int MaxPeriodDays = 366;
    public const int MaxRecipients = 20;

    private static Guid Tenant(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(Claims.Tenant)!);
    private static IResult Problem(string message) => Results.BadRequest(new { error = message });

    public static void MapSla(this WebApplication app)
    {
        var read = app.MapGroup("/api/sla").RequireAuthorization();
        var admin = app.MapGroup("/api/sla").RequireAuthorization("admin");

        read.MapGet("/report", async (string? from, string? to, ClaimsPrincipal u, SlaReportBuilder b, AppDb db,
            ILogger<SlaReportBuilder> log, CancellationToken ct) =>
        {
            var now = DateTimeOffset.UtcNow;
            var settings = await SlaSettingsStore.GetOrCreateAsync(db, Tenant(u), now, ct);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, SlaReportBuilder.ResolveZone(settings.TimeZoneId, log)).DateTime);
            if (ValidatePeriod(from, to, out var f, out var t, today) is { } err) return Problem(err);
            return Results.Ok(await b.BuildAsync(Tenant(u), f, t, now, ct));
        });

        admin.MapPost("/report/send", async (SendReportInput input, ClaimsPrincipal u, SlaReportBuilder b, AppDb db, EmailSender email,
            IConfiguration config, ILogger<SlaReportBuilder> log, CancellationToken ct) =>
        {
            var now = DateTimeOffset.UtcNow;
            var settings = await SlaSettingsStore.GetOrCreateAsync(db, Tenant(u), now, ct);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, SlaReportBuilder.ResolveZone(settings.TimeZoneId, log)).DateTime);
            if (ValidatePeriod(input.From, input.To, out var f, out var t, today) is { } err) return Problem(err);
            if (string.IsNullOrWhiteSpace(settings.ReportRecipients))
                return Problem("Informe pelo menos um destinatário para o relatório mensal e salve as configurações.");
            var report = await b.BuildAsync(Tenant(u), f, t, now, ct);
            var (subject, html, text) = SlaReportEmail.Render(report, config["App:PublicUrl"]);
            try
            {
                await email.SendHtmlAsync(await email.ResolveAsync(Tenant(u), ct), settings.ReportRecipients, "[Ativos TI] " + subject, html, text, ct);
                return Results.Ok(new { ok = true });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Mesmo formato do "testar e-mail": 200 com ok=false e a mensagem do servidor SMTP.
                return Results.Ok(new { ok = false, error = ex.Message });
            }
        }).RequireRateLimiting("emailtest");

        admin.MapGet("/settings", async (AppDb db, ClaimsPrincipal u, CancellationToken ct) =>
            Results.Ok(ToDto(await SlaSettingsStore.GetOrCreateAsync(db, Tenant(u), DateTimeOffset.UtcNow, ct))));

        admin.MapPut("/settings", async (SlaSettingsDto input, AppDb db, ClaimsPrincipal u, CancellationToken ct) =>
        {
            if (ValidateSettings(input) is { } err) return Problem(err);
            return Results.Ok(await SaveSettingsAsync(db, Tenant(u), input, DateTimeOffset.UtcNow, ct));
        });
    }

    /// <summary>
    /// Datas "yyyy-MM-dd", de ≤ até, no máximo 366 dias (inclusivo) e, quando <paramref name="today"/> é informado
    /// (hoje no fuso do SLA), início até hoje. Retorna a mensagem de erro ou null.
    /// </summary>
    public static string? ValidatePeriod(string? from, string? to, out DateOnly fromDate, out DateOnly toDate, DateOnly? today = null)
    {
        toDate = default;
        if (!TryParseDate(from, out fromDate) || !TryParseDate(to, out toDate))
            return "Período inválido: informe as datas de início e fim no formato AAAA-MM-DD.";
        if (fromDate > toDate) return "Período inválido: a data inicial é depois da data final.";
        if (today is { } t && fromDate > t) return "Período inválido: a data inicial é no futuro.";
        if (toDate.DayNumber - fromDate.DayNumber + 1 > MaxPeriodDays) return $"Período muito longo: no máximo {MaxPeriodDays} dias.";
        return null;
    }

    private static bool TryParseDate(string? s, out DateOnly d) =>
        DateOnly.TryParseExact(s?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    private static bool TryParseTime(string? s, out TimeOnly t) =>
        TimeOnly.TryParseExact(s?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out t);

    /// <summary>Valida a configuração antes de salvar. Retorna a mensagem de erro (pt-BR) ou null.</summary>
    public static string? ValidateSettings(SlaSettingsDto s)
    {
        foreach (var (label, value) in new[] { ("Crítico", s.CriticalMinutes), ("Alto", s.HighMinutes), ("Atenção", s.WarningMinutes) })
            if (value is <= 0 or > MaxTargetMinutes)
                return $"Prazo do nível {label} inválido: informe de 1 a {MaxTargetMinutes} minutos (30 dias).";

        if (!TryParseTime(s.BusinessStart, out var start) || !TryParseTime(s.BusinessEnd, out var end))
            return "Horário comercial inválido: use o formato HH:MM.";
        if (s.BusinessHoursOnly && end <= start) return "Horário comercial inválido: o fim deve ser depois do início.";

        var days = s.BusinessDays ?? [];
        if (days.Length == 0) return "Escolha pelo menos um dia de atendimento.";
        if (days.Any(d => d is < 0 or > 6) || days.Distinct().Count() != days.Length) return "Dias de atendimento inválidos.";

        var tz = s.TimeZoneId?.Trim() ?? "";
        if (tz.Length == 0 || tz.Length > 64 || !TimeZoneInfo.TryFindSystemTimeZoneById(tz, out _))
            return "Fuso horário inválido.";

        if (double.IsNaN(s.AvailabilityTargetPercent) || s.AvailabilityTargetPercent is < 90 or > 100)
            return "Meta de disponibilidade inválida: informe de 90 a 100%.";
        if (s.OnTimeTargetPercent is { } onTime && (double.IsNaN(onTime) || onTime is < 50 or > 100))
            return "Meta de % no prazo inválida: informe de 50 a 100%.";

        var recipients = SplitRecipients(s.ReportRecipients);
        if (recipients.Count > MaxRecipients) return $"No máximo {MaxRecipients} destinatários para o relatório mensal.";
        if (recipients.FirstOrDefault(e => !IsEmail(e)) is { } bad) return $"E-mail inválido nos destinatários: {bad}";
        if (s.ReportEnabled && recipients.Count == 0) return "Informe pelo menos um destinatário para o relatório mensal.";
        return null;
    }

    private static List<string> SplitRecipients(string? text) =>
        (text ?? "").Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static bool IsEmail(string e)
    {
        var at = e.IndexOf('@');
        return at > 0 && at < e.Length - 1 && e.Length <= 254
               && MimeKit.MailboxAddress.TryParse(e, out var mb) && string.Equals(mb.Address, e, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Grava a configuração (já validada). Nunca altera MeasuredSince. LastReportMonth só muda quando o envio mensal é
    /// ligado pela primeira vez (nunca enviado): passa a ser o mês anterior no fuso da empresa, para o primeiro e-mail
    /// ser o do mês corrente (e não o de um mês passado que não foi medido).
    /// </summary>
    public static async Task<SlaSettingsDto> SaveSettingsAsync(AppDb db, Guid tenantId, SlaSettingsDto i, DateTimeOffset now, CancellationToken ct)
    {
        var s = await SlaSettingsStore.GetOrCreateAsync(db, tenantId, now, ct);
        s.CriticalMinutes = i.CriticalMinutes;
        s.HighMinutes = i.HighMinutes;
        s.WarningMinutes = i.WarningMinutes;
        s.BusinessHoursOnly = i.BusinessHoursOnly;
        TryParseTime(i.BusinessStart, out var start);
        TryParseTime(i.BusinessEnd, out var end);
        s.BusinessStart = start;
        s.BusinessEnd = end;
        s.BusinessDays = (i.BusinessDays ?? []).OrderBy(d => d).ToArray();
        s.TimeZoneId = i.TimeZoneId.Trim();
        s.AvailabilityTargetPercent = i.AvailabilityTargetPercent;
        if (i.OnTimeTargetPercent is { } onTime) s.OnTimeTargetPercent = onTime;
        if (!s.ReportEnabled && i.ReportEnabled && s.LastReportMonth is null)
        {
            var local = TimeZoneInfo.ConvertTime(now, SlaReportBuilder.ResolveZone(s.TimeZoneId));
            s.LastReportMonth = new DateOnly(local.Year, local.Month, 1).AddMonths(-1).ToString("yyyy-MM", CultureInfo.InvariantCulture);
        }
        s.ReportEnabled = i.ReportEnabled;
        var recipients = SplitRecipients(i.ReportRecipients);
        s.ReportRecipients = recipients.Count == 0 ? null : string.Join(", ", recipients);
        s.ShowOnTv = i.ShowOnTv;
        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    private static SlaSettingsDto ToDto(SlaSettings s) => new(
        s.CriticalMinutes, s.HighMinutes, s.WarningMinutes, s.BusinessHoursOnly,
        s.BusinessStart.ToString("HH:mm", CultureInfo.InvariantCulture), s.BusinessEnd.ToString("HH:mm", CultureInfo.InvariantCulture),
        s.BusinessDays, s.TimeZoneId, s.AvailabilityTargetPercent, s.ReportEnabled, s.ReportRecipients, s.ShowOnTv, s.MeasuredSince,
        s.OnTimeTargetPercent);
}

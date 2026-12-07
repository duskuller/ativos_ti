using System.Globalization;
using System.Net;
using System.Text;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>E-mail HTML (estilos inline, tabelas) com o resumo do SLA para a diretoria.</summary>
public static class SlaReportEmail
{
    private static readonly CultureInfo Pt = new("pt-BR");
    private static readonly string[] Months =
        ["janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    /// <summary>"novembro de 2026" para um mês fechado; senão "01/11/2026 a 15/11/2026".</summary>
    public static string PeriodText(DateOnly from, DateOnly to) =>
        from.Day == 1 && to.Year == from.Year && to.Month == from.Month && to.Day == DateTime.DaysInMonth(to.Year, to.Month)
            ? $"{Months[from.Month - 1]} de {from.Year}"
            : $"{from:dd/MM/yyyy} a {to:dd/MM/yyyy}";

    /// <summary>
    /// Igual à tela: até <paramref name="digits"/> casas, sem zeros à direita ("92%", "92,5%", "99,95%"), sempre
    /// arredondado para BAIXO (nunca mostra mais do que o real); null = "—". % no prazo usa 1 casa, disponibilidade 2.
    /// </summary>
    public static string Pct(double? v, int digits = 1)
    {
        if (v is not { } d || double.IsNaN(d)) return "—";
        var r = SlaRules.FloorTo(d, digits);
        return r.ToString("0." + new string('#', digits), Pt) + "%";
    }

    private static string Avail(double? v) => Pct(v, 2);

    private static string Duration(double? minutes)
    {
        if (minutes is not { } m) return "—";
        var total = (int)Math.Round(m);
        return total < 60 ? $"{total} min" : $"{total / 60}h{total % 60:00}";
    }

    public static (string Subject, string Html, string Text) Render(SlaReport r, string? publicUrl = null)
    {
        var period = PeriodText(r.From, r.To);
        var subject = "SLA da TI · " + period;
        var t = r.Totals;
        var empty = t.OnTime + t.Late + t.OpenCount == 0 && r.Incidents.Count == 0 && r.Open.Count == 0;
        // Maiores atrasos = quanto passou do prazo (não o tempo total contado).
        var worst = r.Incidents.Where(i => i.Outcome is SlaOutcome.Late or SlaOutcome.OpenLate)
            .OrderByDescending(i => i.LateMinutes ?? 0).Take(5).ToList();
        var measuredNote = MeasuredSinceNote(r);
        var link = string.IsNullOrWhiteSpace(publicUrl) ? null : publicUrl.Trim().TrimEnd('/') + "/sla";

        const string td = "padding:8px 10px;border-bottom:1px solid #e5e7eb;font-size:14px;color:#111827";
        var goal = r.Targets.OnTimeTargetPercent;
        var goalText = "meta " + Pct(goal);
        // % no prazo com a cor do velocímetro da tela (verde na meta, laranja até 10 pontos abaixo, vermelho abaixo disso).
        string Card(string label, double? value) =>
            $"<td style='padding:12px;background:#f3f4f6;border-radius:6px;text-align:center;width:33%'>" +
            $"<div style='font-size:26px;font-weight:bold;color:{ZoneColor(SlaRules.GoalZone(value, goal, SlaRules.OnTimeScaleMin))}'>{E(Pct(value))}</div>" +
            $"<div style='font-size:12px;color:#6b7280'>{E(label)}</div>" +
            $"<div style='font-size:11px;color:#6b7280;margin-top:2px'>{E(goalText)}</div></td>";

        var h = new StringBuilder();
        h.Append("<div style='font-family:Segoe UI,Arial,sans-serif;max-width:640px;margin:0 auto;color:#111827'>");
        h.Append($"<h2 style='margin:0 0 4px'>SLA da TI · {E(period)}</h2>");
        h.Append($"<div style='color:#6b7280;font-size:13px;margin-bottom:16px'>{E(r.TenantName)}</div>");
        if (measuredNote is not null)
            h.Append($"<p style='font-size:13px;color:#374151;margin:0 0 12px'>{E(measuredNote)}</p>");
        if (empty)
        {
            h.Append("<p style='font-size:15px'>Nenhum incidente no período.</p>");
            h.Append("<table width='100%' cellspacing='0' cellpadding='0' style='margin-top:12px;border-collapse:collapse'>");
            h.Append($"<tr><td style='{td}'>Disponibilidade dos links</td><td style='{td};text-align:right'><b>{E(Avail(t.AvailabilityPercent))}</b></td></tr>");
            h.Append("</table>");
        }
        else
        {
            h.Append("<table role='presentation' width='100%' cellspacing='8' cellpadding='0'><tr>");
            h.Append(Card("No prazo (geral)", t.OnTimePercent));
            h.Append(Card("No prazo (TI)", t.TiPercent));
            h.Append(Card("No prazo (Operadora)", t.OperadoraPercent));
            h.Append("</tr></table>");
            h.Append("<table width='100%' cellspacing='0' cellpadding='0' style='margin-top:12px;border-collapse:collapse'>");
            h.Append($"<tr><td style='{td}'>Incidentes no prazo</td><td style='{td};text-align:right'><b>{t.OnTime}</b></td></tr>");
            h.Append($"<tr><td style='{td}'>Incidentes fora do prazo</td><td style='{td};text-align:right'><b>{t.Late}</b></td></tr>");
            h.Append($"<tr><td style='{td}'>Tempo médio de solução</td><td style='{td};text-align:right'><b>{E(Duration(t.AvgResolutionMinutes))}</b></td></tr>");
            h.Append($"<tr><td style='{td}'>Disponibilidade dos links</td><td style='{td};text-align:right'><b>{E(Avail(t.AvailabilityPercent))}</b></td></tr>");
            h.Append("</table>");
        }

        if (r.Months.Count > 0)
        {
            h.Append("<h3 style='margin:20px 0 6px;font-size:15px'>Últimos meses (% no prazo)</h3>");
            h.Append("<table width='100%' cellspacing='0' cellpadding='0' style='border-collapse:collapse'>");
            foreach (var m in r.Months)
                h.Append($"<tr><td style='{td}'>{E(MonthName(m.Month))}</td><td style='{td};text-align:right'><b>{E(Pct(m.OnTimePercent))}</b></td></tr>");
            h.Append("</table>");
        }

        if (r.Providers.Count > 0)
        {
            h.Append("<h3 style='margin:20px 0 6px;font-size:15px'>Operadoras</h3>");
            h.Append("<table width='100%' cellspacing='0' cellpadding='0' style='border-collapse:collapse'>");
            foreach (var p in r.Providers)
            {
                h.Append($"<tr><td style='{td}'><b>{E(p.Provider)}</b>");
                foreach (var line in ProviderDetails(p))
                    h.Append($"<br><span style='font-size:12px;color:#6b7280'>{E(line)}</span>");
                h.Append($"</td><td style='{td};text-align:right;white-space:nowrap'>{E(Avail(p.AvailabilityPercent))}" +
                         $"<br><span style='font-size:12px;color:#6b7280'>{E(LateRepairsText(p))}</span></td></tr>");
            }
            h.Append("</table>");
        }

        if (worst.Count > 0)
        {
            h.Append("<h3 style='margin:20px 0 6px;font-size:15px'>Maiores atrasos (tempo além do prazo)</h3>");
            h.Append("<table width='100%' cellspacing='0' cellpadding='0' style='border-collapse:collapse'>");
            foreach (var i in worst)
                h.Append($"<tr><td style='{td}'>{E(i.SiteName)} · {E(i.DeviceName)}<br><span style='font-size:12px;color:#6b7280'>{E(CauseText(i))}</span></td>" +
                         $"<td style='{td};text-align:right'>{E(LateText(i))}</td></tr>");
            h.Append("</table>");
        }

        if (r.UnmonitoredHours > 0)
            h.Append($"<p style='margin-top:16px;padding:10px;background:#fef3c7;border-radius:6px;font-size:13px;color:#92400e'>" +
                     $"Atenção: o monitoramento ficou parado por {E(r.UnmonitoredHours.ToString("0.#", Pt))} h no período; esse tempo não conta no SLA.</p>");
        if (link is not null)
            h.Append($"<p style='margin-top:16px;font-size:13px'><a href='{E(link)}' style='color:#2563eb'>Ver detalhes no Ativos TI</a></p>");
        h.Append("</div>");

        var x = new StringBuilder();
        x.AppendLine($"SLA da TI - {period}").AppendLine(r.TenantName).AppendLine();
        if (measuredNote is not null) x.AppendLine(measuredNote).AppendLine();
        if (empty)
        {
            x.AppendLine("Nenhum incidente no período.");
            x.AppendLine($"Disponibilidade dos links: {Avail(t.AvailabilityPercent)}");
        }
        else
        {
            x.AppendLine($"No prazo (geral): {Pct(t.OnTimePercent)} ({goalText})");
            x.AppendLine($"No prazo (TI): {Pct(t.TiPercent)} ({goalText})");
            x.AppendLine($"No prazo (Operadora): {Pct(t.OperadoraPercent)} ({goalText})");
            x.AppendLine($"Incidentes no prazo: {t.OnTime}");
            x.AppendLine($"Incidentes fora do prazo: {t.Late}");
            x.AppendLine($"Tempo médio de solução: {Duration(t.AvgResolutionMinutes)}");
            x.AppendLine($"Disponibilidade dos links: {Avail(t.AvailabilityPercent)}");
        }
        if (r.Months.Count > 0)
        {
            x.AppendLine().AppendLine("Últimos meses (% no prazo):");
            foreach (var m in r.Months) x.AppendLine($"  {MonthName(m.Month)}: {Pct(m.OnTimePercent)}");
        }
        if (r.Providers.Count > 0)
        {
            x.AppendLine().AppendLine("Operadoras:");
            foreach (var p in r.Providers)
            {
                x.AppendLine($"  {p.Provider}: disponibilidade {Avail(p.AvailabilityPercent)}, {LateRepairsText(p)}");
                foreach (var line in ProviderDetails(p)) x.AppendLine($"    {line}");
            }
        }
        if (worst.Count > 0)
        {
            x.AppendLine().AppendLine("Maiores atrasos (tempo além do prazo):");
            foreach (var i in worst) x.AppendLine($"  {i.SiteName} - {i.DeviceName} ({CauseText(i)}): {LateText(i)}");
        }
        if (r.UnmonitoredHours > 0)
            x.AppendLine().AppendLine($"Atenção: monitoramento parado por {r.UnmonitoredHours.ToString("0.#", Pt)} h no período (não conta no SLA).");
        if (link is not null) x.AppendLine().AppendLine(link);

        return (subject, h.ToString(), x.ToString());
    }

    /// <summary>Cor do % no prazo no e-mail; sem dados = cinza escuro (nunca verde).</summary>
    internal static string ZoneColor(SlaGoalZone? zone) => zone switch
    {
        SlaGoalZone.Ok => "#1f8f3a",
        SlaGoalZone.Warning => "#b45309",
        SlaGoalZone.Bad => "#d70015",
        _ => "#111827",
    };

    private static string CauseName(SlaCause c) => c == SlaCause.Operadora ? "Operadora" : "TI";

    /// <summary>"Operadora · Vivo · circuito 123 · Backup" (o que houver); TI = "TI".</summary>
    private static string CauseText(SlaIncidentRow i)
    {
        var parts = new List<string> { CauseName(i.Cause) };
        if (!string.IsNullOrWhiteSpace(i.Provider)) parts.Add(i.Provider);
        if (!string.IsNullOrWhiteSpace(i.CircuitId)) parts.Add("circuito " + i.CircuitId);
        if (i.LinkRole is { } role) parts.Add(role == LinkRole.Backup ? "Backup" : "Principal");
        return string.Join(" · ", parts);
    }

    /// <summary>Linhas de contato e contrato da operadora (só as preenchidas).</summary>
    private static IEnumerable<string> ProviderDetails(SlaProviderRow p)
    {
        var contact = new[] { p.SupportPhone, p.SupportEmail }.OfType<string>().Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
        if (contact.Count > 0) yield return "Suporte: " + string.Join(" · ", contact);
        var contract = new List<string>();
        if (!string.IsNullOrWhiteSpace(p.ContractNumber)) contract.Add("Contrato " + p.ContractNumber);
        if (p.ContractRepairHours is { } h) contract.Add("prazo do contrato " + h.ToString("0.#", Pt) + " h");
        if (contract.Count > 0) yield return string.Join(" · ", contract);
        if (p.Links > 0) yield return $"{p.Links} link(s) em {p.Sites} filial(is) · {p.Outages} queda(s)";
    }

    private static string LateRepairsText(SlaProviderRow p) => $"{p.Late} reparo(s) fora do prazo";

    private static string LateText(SlaIncidentRow i) => "+" + Duration(i.LateMinutes ?? 0) + " além do prazo";

    /// <summary>"SLA medido desde dd/mm/aaaa" quando a medição começou dentro do período (o começo do período não foi medido).</summary>
    private static string? MeasuredSinceNote(SlaReport r)
    {
        var tz = SlaReportBuilder.ResolveZone(r.Targets.TimeZoneId);
        var start = SlaReportBuilder.StartOfDay(r.From, tz);
        var end = SlaReportBuilder.StartOfDay(r.To.AddDays(1), tz);
        if (r.MeasuredSince <= start || r.MeasuredSince >= end) return null;
        return $"SLA medido desde {TimeZoneInfo.ConvertTime(r.MeasuredSince, tz):dd/MM/yyyy}.";
    }

    private static string MonthName(string yyyyMm) =>
        DateOnly.TryParseExact(yyyyMm + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? $"{Months[d.Month - 1]} de {d.Year}" : yyyyMm;
}

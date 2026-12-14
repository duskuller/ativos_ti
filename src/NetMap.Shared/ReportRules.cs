namespace NetMap.Shared;

/// <summary>Tempo fora de um equipamento num período. AvailabilityPercent null = sem número (não medido), nunca 100% inventado.</summary>
public sealed record DowntimeStats(TimeSpan Down, int Count, TimeSpan Longest, double? AvailabilityPercent);

/// <summary>Regras puras dos relatórios (menu Relatórios).</summary>
public static class ReportRules
{
    /// <summary>Último logon conhecido de um computador (coletor ou acesso remoto).</summary>
    public sealed record Logon(string User, DateTimeOffset At);

    /// <summary>
    /// Quedas dentro de [start, end): tempo fora (quedas unidas, sem o tempo sem monitoramento), quantidade e maior queda
    /// (recortadas ao período). <paramref name="measure"/> false (ex.: pode ficar desligado, pausado) = sem disponibilidade.
    /// </summary>
    public static DowntimeStats Downtime(DateTimeOffset start, DateTimeOffset end, IEnumerable<Interval> outages,
        List<Interval> pauses, bool measure)
    {
        if (end < start) end = start;
        var inside = outages.Where(o => o.End > start && o.Start < end).ToList();
        var merged = Intervals.Merge(inside);
        var down = Intervals.Overlap(start, end, merged) - Intervals.Overlap(start, end, Intervals.Intersect(merged, pauses));
        var longest = TimeSpan.Zero;
        foreach (var o in inside)
        {
            var d = (o.End < end ? o.End : end) - (o.Start > start ? o.Start : start);
            if (d > longest) longest = d;
        }
        var unmonitored = Intervals.Overlap(start, end, pauses);
        double? pct = !measure || end - start - unmonitored <= TimeSpan.Zero
            ? null : SlaRules.AvailabilityPercent(end - start, down, unmonitored);
        return new DowntimeStats(down, inside.Count, longest, pct);
    }

    /// <summary>
    /// Última vez que o equipamento respondeu: agora, se está respondendo (Up/Degraded); se parou, quando parou
    /// (<paramref name="since"/>). Outras evidências (coletor, acesso remoto) valem se forem mais recentes.
    /// Estado desconhecido não conta como online.
    /// </summary>
    public static DateTimeOffset? LastOnline(DeviceStatus? status, DateTimeOffset? since, DateTimeOffset now,
        params DateTimeOffset?[] others)
    {
        DateTimeOffset? best = status switch
        {
            DeviceStatus.Up or DeviceStatus.Degraded => now,
            DeviceStatus.Down or DeviceStatus.Unreachable => since,
            _ => null,
        };
        foreach (var o in others)
            if (o is { } t && (best is null || t > best)) best = t > now ? now : t;
        return best;
    }

    /// <summary>Dias inteiros desde <paramref name="t"/> (0 se no futuro); null sem data.</summary>
    public static int? DaysSince(DateTimeOffset? t, DateTimeOffset now) =>
        t is { } v ? Math.Max(0, (int)Math.Floor((now - v).TotalDays)) : null;

    private static readonly System.Text.RegularExpressions.Regex Unsupported = new(
        @"\bWindows (XP|Vista|7|8(\.1)?|10)\b|\bServer (2003|2008|2012)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Windows sem atualizações de segurança da Microsoft (Windows 10 terminou em 14/10/2025; Server 2012 em 2023).</summary>
    public static bool OsUnsupported(string? osLabel) => osLabel is not null && Unsupported.IsMatch(osLabel);

    /// <summary>O logon mais recente entre dois (ignora usuário vazio).</summary>
    public static Logon? Latest(Logon? a, Logon? b)
    {
        if (a is not null && string.IsNullOrWhiteSpace(a.User)) a = null;
        if (b is not null && string.IsNullOrWhiteSpace(b.User)) b = null;
        if (a is null) return b;
        if (b is null) return a;
        return b.At > a.At ? b : a;
    }
}

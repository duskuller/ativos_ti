using System.Globalization;

namespace NetMap.Shared;

public enum SlaLevel { Critical, High, Warning }

/// <summary>Responsável pela causa do incidente.</summary>
public enum SlaCause { Ti, Operadora }

public enum SlaOutcome { OpenOnTime, OpenLate, OnTime, Late }

public sealed record Interval(DateTimeOffset Start, DateTimeOffset End);

/// <summary>
/// Calendário de contagem do SLA: 24x7 ou só horário comercial (janela diária nos dias marcados),
/// sempre no fuso indicado. Formato texto: "America/Fortaleza|24x7" ou
/// "America/Fortaleza|08:00-18:00|1,2,3,4,5,6" (números = DayOfWeek).
/// </summary>
public sealed record SlaCalendar(
    string TimeZoneId, bool BusinessHoursOnly, TimeOnly Start, TimeOnly End, IReadOnlyList<DayOfWeek> Days)
{
    public static SlaCalendar Default { get; } = new(
        "America/Fortaleza", false, new TimeOnly(8, 0), new TimeOnly(18, 0),
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday]);

    public string Serialize() => BusinessHoursOnly
        ? string.Create(CultureInfo.InvariantCulture,
            $"{TimeZoneId}|{Start:HH\\:mm}-{End:HH\\:mm}|{string.Join(',', Days.Select(d => (int)d))}")
        : $"{TimeZoneId}|24x7";

    public static SlaCalendar Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Calendário vazio.", nameof(text));
        var parts = text.Split('|');
        var tzId = parts[0].Trim();
        ResolveZone(tzId); // valida o fuso

        if (parts.Length == 2 && parts[1].Trim() == "24x7")
            return Default with { TimeZoneId = tzId };

        if (parts.Length != 3) throw new ArgumentException($"Calendário inválido: '{text}'.", nameof(text));
        var range = parts[1].Split('-');
        if (range.Length != 2
            || !TimeOnly.TryParseExact(range[0].Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || !TimeOnly.TryParseExact(range[1].Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
            throw new ArgumentException($"Horário inválido: '{parts[1]}'.", nameof(text));

        var days = new List<DayOfWeek>();
        foreach (var s in parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n is < 0 or > 6)
                throw new ArgumentException($"Dia inválido: '{s}'.", nameof(text));
            days.Add((DayOfWeek)n);
        }
        return new SlaCalendar(tzId, true, start, end, days);
    }

    internal static TimeZoneInfo ResolveZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new ArgumentException($"Fuso horário inválido: '{id}'.", nameof(id), e);
        }
    }

    // Record com lista: igualdade por valor comparando a sequência de dias.
    public bool Equals(SlaCalendar? other) =>
        other is not null
        && TimeZoneId == other.TimeZoneId
        && BusinessHoursOnly == other.BusinessHoursOnly
        && Start == other.Start
        && End == other.End
        && Days.SequenceEqual(other.Days);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(TimeZoneId); h.Add(BusinessHoursOnly); h.Add(Start); h.Add(End);
        foreach (var d in Days) h.Add(d);
        return h.ToHashCode();
    }
}

/// <summary>Resultado comparado à meta: dentro, até 10 pontos abaixo, muito abaixo.</summary>
public enum SlaGoalZone { Ok, Warning, Bad }

public sealed record SlaFacts(
    DateTimeOffset StartedAt, DateTimeOffset? EndedAt, int TargetMinutes,
    DateTimeOffset? EscalatedAt, int? EscalatedTargetMinutes, SlaCalendar Calendar);

/// <summary>DecidedAt = fim (no prazo) ou instante em que venceu (atrasado); null se aberto no prazo.</summary>
public sealed record SlaEvaluation(SlaOutcome Outcome, TimeSpan Counted, TimeSpan? Remaining, DateTimeOffset? DecidedAt);

/// <summary>Regras puras do SLA de incidentes (prazo, pausas, disponibilidade). Sem I/O, testáveis.</summary>
public static class SlaRules
{
    private const int MaxDays = 400;

    public static TimeSpan Counted(DateTimeOffset from, DateTimeOffset to, SlaCalendar cal, IReadOnlyList<Interval> pauses)
    {
        if (to <= from) return TimeSpan.Zero;
        var tz = SlaCalendar.ResolveZone(cal.TimeZoneId);
        var date = LocalDate(from, tz);
        var lastDate = LocalDate(to, tz);
        var total = TimeSpan.Zero;
        for (; date <= lastDate; date = date.AddDays(1))
            foreach (var (s, e) in DaySegments(date, cal, tz, pauses))
            {
                var cs = s > from ? s : from;
                var ce = e < to ? e : to;
                if (ce > cs) total += ce - cs;
            }
        return total;
    }

    /// <summary>Instante em que o tempo contado a partir de <paramref name="from"/> atinge <paramref name="minutes"/>.</summary>
    public static DateTimeOffset ReachAt(DateTimeOffset from, int minutes, SlaCalendar cal, IReadOnlyList<Interval> pauses)
    {
        var remaining = TimeSpan.FromMinutes(minutes);
        if (remaining <= TimeSpan.Zero) return from;
        var tz = SlaCalendar.ResolveZone(cal.TimeZoneId);
        var date = LocalDate(from, tz);
        for (var i = 0; i < MaxDays; i++, date = date.AddDays(1))
            foreach (var (s, e) in DaySegments(date, cal, tz, pauses))
            {
                var cs = s > from ? s : from;
                if (e <= cs) continue;
                var len = e - cs;
                if (len >= remaining) return cs + remaining;
                remaining -= len;
            }
        throw new InvalidOperationException("Calendário sem janelas de contagem alcançáveis.");
    }

    /// <summary>Vencimento do incidente: prazo original ou o da escalada, o que vier primeiro (já com as pausas).</summary>
    public static DateTimeOffset DueAt(SlaFacts f, IReadOnlyList<Interval> pauses)
    {
        var due = ReachAt(f.StartedAt, f.TargetMinutes, f.Calendar, pauses);
        if (f.EscalatedAt is { } esc && f.EscalatedTargetMinutes is { } escMin)
        {
            var escDue = ReachAt(esc, escMin, f.Calendar, pauses);
            if (escDue < due) due = escDue;
        }
        return due;
    }

    public static SlaEvaluation Evaluate(SlaFacts f, DateTimeOffset now, IReadOnlyList<Interval> pauses) =>
        Evaluate(f, now, pauses, DueAt(f, pauses));

    /// <summary>Igual à outra sobrecarga, com o vencimento já calculado por <see cref="DueAt"/> (evita recalcular).</summary>
    public static SlaEvaluation Evaluate(SlaFacts f, DateTimeOffset now, IReadOnlyList<Interval> pauses, DateTimeOffset due)
    {

        if (f.EndedAt is { } end)
        {
            var counted = Counted(f.StartedAt, end, f.Calendar, pauses);
            return end <= due
                ? new SlaEvaluation(SlaOutcome.OnTime, counted, null, end)
                : new SlaEvaluation(SlaOutcome.Late, counted, null, due);
        }

        var open = Counted(f.StartedAt, now, f.Calendar, pauses);
        return now <= due
            ? new SlaEvaluation(SlaOutcome.OpenOnTime, open, Counted(now, due, f.Calendar, pauses), null)
            : new SlaEvaluation(SlaOutcome.OpenLate, open, null, due);
    }

    /// <summary>Gateway ou crítico + Down = Critical; Down = High; Degraded = Warning.</summary>
    public static SlaLevel LevelFor(bool isGateway, bool isCritical, DeviceStatus status)
    {
        if (status == DeviceStatus.Down) return isGateway || isCritical ? SlaLevel.Critical : SlaLevel.High;
        return SlaLevel.Warning;
    }

    /// <summary>Link principal fora = Critical; link de backup fora = High se outro link segue no ar, senão Critical.</summary>
    public static SlaLevel LinkLevel(bool isPrimary, bool anotherLinkUp) =>
        isPrimary || !anotherLinkUp ? SlaLevel.Critical : SlaLevel.High;

    public static int TargetFor(SlaLevel level, int critical, int high, int warning) => level switch
    {
        SlaLevel.Critical => critical,
        SlaLevel.High => high,
        _ => warning,
    };

    /// <summary>Critical &gt; High &gt; Warning.</summary>
    public static bool IsStricter(SlaLevel a, SlaLevel b) => a < b;

    /// <summary>
    /// % no prazo com uma casa, sempre arredondado para BAIXO (nunca mostra mais do que o real: 1999/2000 = 99,9%,
    /// 2/3 = 66,6%). Conta com inteiros para não sofrer com erro de ponto flutuante.
    /// </summary>
    public static double? OnTimePercent(int onTime, int late)
    {
        var total = onTime + late;
        return total == 0 ? null : (long)onTime * 1000 / total / 10.0;
    }

    /// <summary>Disponibilidade com duas casas, arredondada para BAIXO (99,996% = 99,99%, nunca 100% com queda).</summary>
    public static double AvailabilityPercent(TimeSpan period, TimeSpan down, TimeSpan unmonitored)
    {
        var denom = period - unmonitored;
        if (denom <= TimeSpan.Zero) return 100;
        var pct = Math.Clamp(100.0 * (1 - down.TotalSeconds / denom.TotalSeconds), 0, 100);
        return FloorTo(pct, 2);
    }

    /// <summary>Arredonda para baixo com <paramref name="decimals"/> casas (tolerância mínima para erro de ponto flutuante).</summary>
    public static double FloorTo(double value, int decimals)
    {
        var f = Math.Pow(10, decimals);
        return Math.Floor(value * f + 1e-9) / f;
    }

    /// <summary>
    /// Faixa de um resultado comparado à meta (velocímetros da tela e cor no e-mail): na meta ou acima = Ok; até 10 pontos
    /// abaixo (sem passar do início da escala <paramref name="scaleMin"/>) = Warning; mais abaixo = Bad. null = sem dados
    /// (nunca verde).
    /// </summary>
    public static SlaGoalZone? GoalZone(double? value, double target, double scaleMin)
    {
        if (value is not { } v || double.IsNaN(v)) return null;
        var warnFrom = Math.Max(scaleMin, target - 10);
        return v + 1e-9 >= target ? SlaGoalZone.Ok : v + 1e-9 >= warnFrom ? SlaGoalZone.Warning : SlaGoalZone.Bad;
    }

    /// <summary>Início da escala do velocímetro de % no prazo (valores abaixo ficam no começo).</summary>
    public const double OnTimeScaleMin = 50;
    /// <summary>Início da escala do velocímetro de disponibilidade.</summary>
    public const double AvailabilityScaleMin = 95;

    public static TimeSpan AllowedDowntime(TimeSpan period, double targetPercent) =>
        TimeSpan.FromTicks((long)Math.Round(period.Ticks * (1 - targetPercent / 100.0)));

    // ---- internos ----

    private static DateTime LocalDate(DateTimeOffset t, TimeZoneInfo tz) =>
        TimeZoneInfo.ConvertTime(t, tz).Date;

    private static DateTimeOffset At(DateTime local, TimeZoneInfo tz)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, tz.GetUtcOffset(unspecified));
    }

    /// <summary>Janelas de contagem de um dia local, já sem as pausas.</summary>
    private static List<(DateTimeOffset S, DateTimeOffset E)> DaySegments(
        DateTime date, SlaCalendar cal, TimeZoneInfo tz, IReadOnlyList<Interval> pauses)
    {
        var segs = new List<(DateTimeOffset, DateTimeOffset)>();
        if (!cal.BusinessHoursOnly)
            segs.Add((At(date, tz), At(date.AddDays(1), tz)));
        else if (cal.Days.Contains(date.DayOfWeek) && cal.End > cal.Start)
            segs.Add((At(date.Add(cal.Start.ToTimeSpan()), tz), At(date.Add(cal.End.ToTimeSpan()), tz)));

        foreach (var p in pauses)
        {
            if (segs.Count == 0) break;
            var next = new List<(DateTimeOffset, DateTimeOffset)>();
            foreach (var (s, e) in segs)
            {
                if (p.End <= s || p.Start >= e) { next.Add((s, e)); continue; }
                if (p.Start > s) next.Add((s, p.Start));
                if (p.End < e) next.Add((p.End, e));
            }
            segs = next;
        }
        segs.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return segs;
    }
}

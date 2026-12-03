using NetMap.Shared;

namespace NetMap.Tests;

public class SlaRulesTests
{
    private static readonly TimeSpan Fortaleza = TimeSpan.FromHours(-3);

    // Horário local de Fortaleza (UTC-3, sem horário de verão).
    private static DateTimeOffset L(int y, int mo, int d, int h, int mi = 0) =>
        new(y, mo, d, h, mi, 0, Fortaleza);

    private static readonly SlaCalendar Biz = new(
        "America/Fortaleza", true, new TimeOnly(8, 0), new TimeOnly(18, 0),
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday]);

    private static readonly IReadOnlyList<Interval> NoPauses = [];

    [Fact]
    public void Counted_24x7_is_wall_time()
    {
        var r = SlaRules.Counted(L(2026, 12, 4, 10), L(2026, 12, 4, 14, 30), SlaCalendar.Default, NoPauses);
        Assert.Equal(TimeSpan.FromMinutes(270), r);
    }

    [Fact]
    public void Counted_business_hours_skips_night_and_sunday()
    {
        // sábado 17:00 -> segunda 09:00: 1h (sáb) + domingo 0 + 1h (seg) = 2h
        var r = SlaRules.Counted(L(2026, 12, 5, 17), L(2026, 12, 7, 9), Biz, NoPauses);
        Assert.Equal(TimeSpan.FromHours(2), r);
    }

    [Fact]
    public void Counted_subtracts_pauses()
    {
        var pauses = new[] { new Interval(L(2026, 12, 4, 11), L(2026, 12, 4, 12)) };
        var r = SlaRules.Counted(L(2026, 12, 4, 10), L(2026, 12, 4, 14), SlaCalendar.Default, pauses);
        Assert.Equal(TimeSpan.FromHours(3), r);
    }

    [Fact]
    public void ReachAt_business_hours_rolls_to_next_day()
    {
        // sexta 17:00 + 240 min: 1h na sexta, 3h no sábado a partir das 08:00 = 11:00
        var r = SlaRules.ReachAt(L(2026, 12, 4, 17), 240, Biz, NoPauses);
        Assert.Equal(L(2026, 12, 5, 11), r);
    }

    [Fact]
    public void Evaluate_resolved_within_target_is_on_time()
    {
        var f = new SlaFacts(L(2026, 12, 4, 8), L(2026, 12, 4, 11), 240, null, null, SlaCalendar.Default);
        var e = SlaRules.Evaluate(f, L(2026, 12, 4, 20), NoPauses);
        Assert.Equal(SlaOutcome.OnTime, e.Outcome);
        Assert.Equal(L(2026, 12, 4, 11), e.DecidedAt);
        Assert.Equal(TimeSpan.FromHours(3), e.Counted);
    }

    [Fact]
    public void Evaluate_late_decided_at_due_moment()
    {
        var open = new SlaFacts(L(2026, 12, 4, 8), null, 240, null, null, SlaCalendar.Default);
        var e1 = SlaRules.Evaluate(open, L(2026, 12, 4, 13), NoPauses);
        Assert.Equal(SlaOutcome.OpenLate, e1.Outcome);
        Assert.Equal(L(2026, 12, 4, 12), e1.DecidedAt);

        var closed = open with { EndedAt = L(2026, 12, 4, 14) };
        var e2 = SlaRules.Evaluate(closed, L(2026, 12, 4, 20), NoPauses);
        Assert.Equal(SlaOutcome.Late, e2.Outcome);
        Assert.Equal(L(2026, 12, 4, 12), e2.DecidedAt);
    }

    [Fact]
    public void Evaluate_open_on_time_has_remaining_and_no_decision()
    {
        var open = new SlaFacts(L(2026, 12, 4, 8), null, 240, null, null, SlaCalendar.Default);
        var e = SlaRules.Evaluate(open, L(2026, 12, 4, 10), NoPauses);
        Assert.Equal(SlaOutcome.OpenOnTime, e.Outcome);
        Assert.Null(e.DecidedAt);
        Assert.Equal(TimeSpan.FromHours(2), e.Remaining);
    }

    [Fact]
    public void Evaluate_escalation_caps_at_original()
    {
        var start = L(2026, 12, 4, 0);
        var f1 = new SlaFacts(start, null, 1440, L(2026, 12, 4, 20), 480, SlaCalendar.Default);
        var e1 = SlaRules.Evaluate(f1, L(2026, 12, 5, 12), NoPauses);
        Assert.Equal(SlaOutcome.OpenLate, e1.Outcome);
        Assert.Equal(L(2026, 12, 5, 0), e1.DecidedAt);

        var f2 = new SlaFacts(start, null, 1440, L(2026, 12, 4, 2), 480, SlaCalendar.Default);
        var e2 = SlaRules.Evaluate(f2, L(2026, 12, 4, 12), NoPauses);
        Assert.Equal(SlaOutcome.OpenLate, e2.Outcome);
        Assert.Equal(L(2026, 12, 4, 10), e2.DecidedAt);
    }

    [Fact]
    public void Evaluate_pause_extends_due()
    {
        var pauses = new[] { new Interval(L(2026, 12, 4, 9), L(2026, 12, 4, 10)) };
        var f = new SlaFacts(L(2026, 12, 4, 8), null, 240, null, null, SlaCalendar.Default);
        var e = SlaRules.Evaluate(f, L(2026, 12, 4, 12, 30), pauses);
        Assert.Equal(SlaOutcome.OpenOnTime, e.Outcome);
        var e2 = SlaRules.Evaluate(f, L(2026, 12, 4, 13, 30), pauses);
        Assert.Equal(SlaOutcome.OpenLate, e2.Outcome);
        Assert.Equal(L(2026, 12, 4, 13), e2.DecidedAt);
    }

    [Fact]
    public void ReachAt_calendar_without_reachable_windows_throws()
    {
        var empty = Biz with { Days = [] };
        Assert.Throws<InvalidOperationException>(() => SlaRules.ReachAt(L(2026, 12, 4, 8), 60, empty, NoPauses));
    }

    [Fact]
    public void LevelFor_rules()
    {
        Assert.Equal(SlaLevel.Critical, SlaRules.LevelFor(true, false, DeviceStatus.Down));
        Assert.Equal(SlaLevel.Critical, SlaRules.LevelFor(false, true, DeviceStatus.Down));
        Assert.Equal(SlaLevel.High, SlaRules.LevelFor(false, false, DeviceStatus.Down));
        Assert.Equal(SlaLevel.Warning, SlaRules.LevelFor(false, false, DeviceStatus.Degraded));
        Assert.Equal(SlaLevel.Warning, SlaRules.LevelFor(true, false, DeviceStatus.Degraded));
    }

    [Fact]
    public void TargetFor_and_IsStricter()
    {
        Assert.Equal(10, SlaRules.TargetFor(SlaLevel.Critical, 10, 20, 30));
        Assert.Equal(20, SlaRules.TargetFor(SlaLevel.High, 10, 20, 30));
        Assert.Equal(30, SlaRules.TargetFor(SlaLevel.Warning, 10, 20, 30));
        Assert.True(SlaRules.IsStricter(SlaLevel.Critical, SlaLevel.High));
        Assert.True(SlaRules.IsStricter(SlaLevel.High, SlaLevel.Warning));
        Assert.False(SlaRules.IsStricter(SlaLevel.Warning, SlaLevel.High));
        Assert.False(SlaRules.IsStricter(SlaLevel.High, SlaLevel.High));
    }

    [Fact]
    public void Summarize_empty_has_null_percent()
    {
        Assert.Null(SlaRules.OnTimePercent(0, 0));
        Assert.Equal(92.0, SlaRules.OnTimePercent(46, 4));
    }

    [Fact]
    public void Availability_excludes_unmonitored()
    {
        Assert.Equal(80.0, SlaRules.AvailabilityPercent(TimeSpan.FromHours(10), TimeSpan.FromHours(1), TimeSpan.FromHours(5)));
        Assert.Equal(90.0, SlaRules.AvailabilityPercent(TimeSpan.FromHours(10), TimeSpan.FromHours(1), TimeSpan.Zero));
        Assert.Equal(100.0, SlaRules.AvailabilityPercent(TimeSpan.FromHours(10), TimeSpan.Zero, TimeSpan.FromHours(10)));
    }

    [Fact]
    public void Percentages_are_floored_never_rounded_up()
    {
        // % no prazo: uma casa, para baixo.
        Assert.Equal(99.9, SlaRules.OnTimePercent(1999, 1));
        Assert.Equal(66.6, SlaRules.OnTimePercent(2, 1));
        Assert.Equal(33.3, SlaRules.OnTimePercent(1, 2));
        Assert.Equal(100.0, SlaRules.OnTimePercent(5, 0));
        Assert.Equal(0.0, SlaRules.OnTimePercent(0, 3));
        Assert.Equal(99.9, SlaRules.OnTimePercent(9999, 1));      // 99,99 → 99,9 (nunca 100 com atraso)
        // Disponibilidade: duas casas, para baixo (99,996% = 99,99%, nunca 100% com queda).
        var period = TimeSpan.FromSeconds(100000);
        Assert.Equal(99.99, SlaRules.AvailabilityPercent(period, TimeSpan.FromSeconds(4), TimeSpan.Zero));
        Assert.Equal(99.99, SlaRules.AvailabilityPercent(period, TimeSpan.FromSeconds(10), TimeSpan.Zero)); // exato, sem cair para 99,98
        Assert.Equal(95.45, SlaRules.AvailabilityPercent(TimeSpan.FromHours(24), TimeSpan.FromHours(1), TimeSpan.FromHours(2)));
        Assert.Equal(66.66, SlaRules.AvailabilityPercent(TimeSpan.FromHours(3), TimeSpan.FromHours(1), TimeSpan.Zero));
    }

    [Fact]
    public void AllowedDowntime_from_target_percent()
    {
        Assert.Equal(TimeSpan.FromHours(1), SlaRules.AllowedDowntime(TimeSpan.FromHours(10), 90));
    }

    [Fact]
    public void Calendar_roundtrip()
    {
        Assert.Equal("America/Fortaleza|24x7", SlaCalendar.Default.Serialize());
        Assert.Equal("America/Fortaleza|08:00-18:00|1,2,3,4,5,6", Biz.Serialize());
        Assert.True(SlaCalendar.Parse(SlaCalendar.Default.Serialize()) == SlaCalendar.Default);
        Assert.True(SlaCalendar.Parse(Biz.Serialize()) == Biz);
        Assert.Throws<ArgumentException>(() => SlaCalendar.Parse("Nao/Existe|24x7"));
    }

    [Theory]
    [InlineData(92.0, 90.0, 50.0, SlaGoalZone.Ok)]
    [InlineData(90.0, 90.0, 50.0, SlaGoalZone.Ok)]
    [InlineData(89.9, 90.0, 50.0, SlaGoalZone.Warning)]
    [InlineData(80.0, 90.0, 50.0, SlaGoalZone.Warning)]
    [InlineData(79.9, 90.0, 50.0, SlaGoalZone.Bad)]
    [InlineData(99.5, 99.5, 95.0, SlaGoalZone.Ok)]
    [InlineData(95.0, 99.5, 95.0, SlaGoalZone.Warning)]   // faixa laranja não passa do início da escala
    [InlineData(94.99, 99.5, 95.0, SlaGoalZone.Bad)]
    public void Goal_zone_compares_with_target(double value, double target, double min, SlaGoalZone expected) =>
        Assert.Equal(expected, SlaRules.GoalZone(value, target, min));

    [Fact]
    public void Goal_zone_without_data_is_null_never_green()
    {
        Assert.Null(SlaRules.GoalZone(null, 90, 50));
        Assert.Null(SlaRules.GoalZone(double.NaN, 90, 50));
    }
}

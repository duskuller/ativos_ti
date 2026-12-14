using NetMap.Shared;
using Xunit;

namespace NetMap.Tests;

public class ReportRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset H(double h) => T0.AddHours(h);

    [Fact]
    public void Downtime_counts_merged_time_quedas_and_longest()
    {
        // 10 h de período; quedas 1-2 h e 1,5-3 h (unidas = 2 h) e 5-5,5 h.
        var s = ReportRules.Downtime(H(0), H(10),
            [new Interval(H(1), H(2)), new Interval(H(1.5), H(3)), new Interval(H(5), H(5.5))], [], measure: true);
        Assert.Equal(TimeSpan.FromHours(2.5), s.Down);
        Assert.Equal(3, s.Count);
        Assert.Equal(TimeSpan.FromHours(1.5), s.Longest);
        Assert.Equal(75, s.AvailabilityPercent);
    }

    [Fact]
    public void Downtime_clips_to_period_and_ignores_paused_time()
    {
        // Queda começou antes do período e uma pausa (sem monitoramento) cobre 2 h dela.
        var s = ReportRules.Downtime(H(0), H(10), [new Interval(H(-5), H(4))], [new Interval(H(2), H(4))], measure: true);
        Assert.Equal(TimeSpan.FromHours(2), s.Down);
        Assert.Equal(1, s.Count);
        Assert.Equal(TimeSpan.FromHours(4), s.Longest);
        Assert.Equal(75, s.AvailabilityPercent); // 2 h fora de 8 h medidas
    }

    [Fact]
    public void Downtime_without_measure_or_period_has_no_percent()
    {
        Assert.Null(ReportRules.Downtime(H(0), H(10), [], [], measure: false).AvailabilityPercent);
        Assert.Null(ReportRules.Downtime(H(5), H(5), [], [], measure: true).AvailabilityPercent);
        Assert.Null(ReportRules.Downtime(H(0), H(10), [], [new Interval(H(0), H(10))], measure: true).AvailabilityPercent);
        Assert.Equal(100, ReportRules.Downtime(H(0), H(10), [], [], measure: true).AvailabilityPercent);
    }

    [Fact]
    public void Outages_outside_the_period_do_not_count()
    {
        var s = ReportRules.Downtime(H(0), H(10), [new Interval(H(-3), H(-1)), new Interval(H(11), H(12))], [], measure: true);
        Assert.Equal(0, s.Count);
        Assert.Equal(TimeSpan.Zero, s.Longest);
    }

    [Theory]
    [InlineData(DeviceStatus.Up, true)]
    [InlineData(DeviceStatus.Degraded, true)]
    [InlineData(DeviceStatus.Down, false)]
    [InlineData(DeviceStatus.Unreachable, false)]
    public void LastOnline_is_now_when_answering_else_when_it_stopped(DeviceStatus status, bool online)
    {
        var now = H(100);
        var r = ReportRules.LastOnline(status, H(40), now);
        Assert.Equal(online ? now : H(40), r);
    }

    [Fact]
    public void LastOnline_uses_the_most_recent_other_evidence()
    {
        var now = H(100);
        Assert.Equal(H(60), ReportRules.LastOnline(DeviceStatus.Down, H(40), now, H(60), null, H(50)));
        Assert.Null(ReportRules.LastOnline(null, null, now));
        Assert.Equal(H(70), ReportRules.LastOnline(DeviceStatus.Unknown, H(10), now, H(70)));
        // Unknown sem outra evidência: não inventa "online".
        Assert.Null(ReportRules.LastOnline(DeviceStatus.Unknown, H(10), now));
    }

    [Fact]
    public void DaysSince_rounds_down_and_never_negative()
    {
        var now = H(100);
        Assert.Equal(4, ReportRules.DaysSince(now.AddDays(-4.9), now));
        Assert.Equal(0, ReportRules.DaysSince(now.AddHours(2), now));
        Assert.Null(ReportRules.DaysSince(null, now));
    }

    [Fact]
    public void Latest_picks_most_recent_logon()
    {
        var a = new ReportRules.Logon("EMPRESA\\ana", H(1));
        var b = new ReportRules.Logon("EMPRESA\\bia", H(5));
        Assert.Equal(b, ReportRules.Latest(a, b));
        Assert.Equal(a, ReportRules.Latest(a, null));
        Assert.Equal(a, ReportRules.Latest(new ReportRules.Logon(" ", H(9)), a));
        Assert.Null(ReportRules.Latest(null, null));
    }

    [Theory]
    [InlineData("Windows 10 Pro 22H2", true)]
    [InlineData("Microsoft Windows 7 Professional", true)]
    [InlineData("Windows 8.1 Pro", true)]
    [InlineData("Windows Server 2012 R2 Standard", true)]
    [InlineData("Windows Server 2008 R2", true)]
    [InlineData("Windows 11 Pro 26H2", false)]
    [InlineData("Windows Server 2022 Standard", false)]
    [InlineData("Windows Server 2016 Standard", false)]
    [InlineData(null, false)]
    public void OsUnsupported_flags_windows_without_microsoft_support(string? label, bool expected) =>
        Assert.Equal(expected, ReportRules.OsUnsupported(label));
}

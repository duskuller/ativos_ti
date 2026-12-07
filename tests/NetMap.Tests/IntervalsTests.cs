using NetMap.Shared;

namespace NetMap.Tests;

public class IntervalsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset H(double h) => T0.AddHours(h);
    private static Interval I(double a, double b) => new(H(a), H(b));

    [Fact]
    public void Site_down_is_intersection_of_existing_links()
    {
        var down = Intervals.SiteDown([([I(1, 3)], T0), ([I(2, 5)], T0)], T0);
        Assert.Equal([I(2, 3)], down);
    }

    [Fact]
    public void Link_added_later_does_not_hold_site_up_before_it_existed()
    {
        // Principal fora de 1 h a 3 h; backup só virou link às 10 h: a queda continua (backup não existia).
        var down = Intervals.SiteDown([([I(1, 3)], T0), ([I(20, 21)], H(10))], T0);
        Assert.Equal([I(1, 3)], down);
        Assert.Equal(TimeSpan.FromHours(2), Intervals.Overlap(T0, H(48), down));
    }

    [Fact]
    public void Site_with_only_late_links_starts_at_earliest_link()
    {
        // Um só link, marcado às 10 h: antes disso a filial não é medida (siteStart = 10 h), não fica "fora".
        var down = Intervals.SiteDown([([], H(10))], H(10));
        Assert.Empty(down);
        Assert.Equal(H(10), Intervals.LinkStart(T0, H(10)));
        Assert.Equal(T0, Intervals.LinkStart(T0, null));
        Assert.Equal(T0, Intervals.LinkStart(T0, H(-5)));
    }

    [Fact]
    public void No_links_no_downtime() => Assert.Empty(Intervals.SiteDown([], T0));
}

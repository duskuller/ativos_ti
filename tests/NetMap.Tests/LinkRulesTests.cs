using NetMap.Shared;
using Xunit;

namespace NetMap.Tests;

public class LinkRulesTests
{
    public static IEnumerable<object?[]> CombinedCases() =>
    [
        [Array.Empty<DeviceStatus>(), null],
        [new[] { DeviceStatus.Down }, DeviceStatus.Down],
        [new[] { DeviceStatus.Down, DeviceStatus.Down }, DeviceStatus.Down],
        [new[] { DeviceStatus.Down, DeviceStatus.Up }, DeviceStatus.Degraded],
        [new[] { DeviceStatus.Degraded, DeviceStatus.Up }, DeviceStatus.Degraded],
        [new[] { DeviceStatus.Unknown, DeviceStatus.Unknown }, DeviceStatus.Unknown],
        [new[] { DeviceStatus.Down, DeviceStatus.Unknown }, DeviceStatus.Degraded], // um ainda pode estar no ar: não é "todos fora"
        [new[] { DeviceStatus.Up, DeviceStatus.Up }, DeviceStatus.Up],
    ];

    [Theory]
    [MemberData(nameof(CombinedCases))]
    public void Combined_link(DeviceStatus[] links, DeviceStatus? expected) => Assert.Equal(expected, SiteRules.CombinedLink(links));

    [Fact]
    public void One_link_down_of_two_is_warning_not_linkdown()
        => Assert.Equal(SiteStatus.Warning, SiteRules.Site(SiteRules.CombinedLink([DeviceStatus.Down, DeviceStatus.Up]),
            [DeviceStatus.Down, DeviceStatus.Up, DeviceStatus.Up]));

    [Fact]
    public void Device_is_unreachable_only_when_all_links_down()
    {
        Assert.Equal(DeviceStatus.Down, SiteRules.Effective(DeviceStatus.Down, false, SiteRules.CombinedLink([DeviceStatus.Down, DeviceStatus.Up])));
        Assert.Equal(DeviceStatus.Unreachable, SiteRules.Effective(DeviceStatus.Down, false, SiteRules.CombinedLink([DeviceStatus.Down, DeviceStatus.Down])));
    }

    [Theory]
    [InlineData(true, true, SlaLevel.Critical)]
    [InlineData(true, false, SlaLevel.Critical)]
    [InlineData(false, true, SlaLevel.High)]
    [InlineData(false, false, SlaLevel.Critical)]
    public void Link_level(bool primary, bool otherUp, SlaLevel expected) => Assert.Equal(expected, SlaRules.LinkLevel(primary, otherUp));
}

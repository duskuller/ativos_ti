using NetMap.Shared;

namespace NetMap.Tests;

public class DiscoveryTests
{
    [Fact]
    public void Expands_cidr_without_network_and_broadcast()
    {
        Assert.True(Discovery.TryExpand("10.2.1.0/24", out var ips, out _));
        Assert.Equal(254, ips.Count);
        Assert.Equal("10.2.1.1", ips[0].ToString());
        Assert.Equal("10.2.1.254", ips[^1].ToString());
    }

    [Fact]
    public void Expands_single_ip_and_range()
    {
        Assert.True(Discovery.TryExpand("10.2.1.50", out var one, out _));
        Assert.Single(one);
        Assert.True(Discovery.TryExpand("10.2.1.10-10.2.1.20", out var range, out _));
        Assert.Equal(11, range.Count);
    }

    [Theory]
    [InlineData("10.0.0.0/16")]
    [InlineData("10.2.1.0/33")]
    [InlineData("10.2.1.999")]
    [InlineData("")]
    [InlineData("10.2.1.50-10.2.1.10")]
    public void Rejects_bad_or_huge_targets(string target)
    {
        Assert.False(Discovery.TryExpand(target, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Theory]
    [InlineData("0.0.0.0-255.255.255.255")]
    [InlineData("255.255.255.0-255.255.255.255", 256)]
    [InlineData("255.255.255.255/32", 1)]
    [InlineData("255.255.255.254/31", 2)]
    [InlineData("255.255.252.0/22", 1022)]
    public void Top_of_address_space_does_not_overflow(string target, int expected = -1)
    {
        // Antes: o contador uint estourava em 255.255.255.255 e o laço nunca terminava (servidor/agente travado).
        var ok = Discovery.TryExpand(target, out var ips, out _);
        if (expected < 0) Assert.False(ok);
        else { Assert.True(ok); Assert.Equal(expected, ips.Count); }
    }

    [Fact]
    public void Accepts_up_to_slash_22() => Assert.True(Discovery.TryExpand("10.2.0.0/22", out var ips, out _) && ips.Count == 1022);

    [Theory]
    [InlineData(new[] { 80, 9100 }, null, null, DeviceCategory.Printer)]
    [InlineData(new[] { 5060, 80 }, null, null, DeviceCategory.IpPhone)]
    [InlineData(new[] { 554, 80 }, null, null, DeviceCategory.Camera)]
    [InlineData(new[] { 3389, 445 }, null, null, DeviceCategory.Desktop)]
    [InlineData(new[] { 22, 80 }, "Cisco IOS Software, C2960 Catalyst switch", null, DeviceCategory.Switch)]
    [InlineData(new[] { 443 }, "FortiGate-60F", null, DeviceCategory.Firewall)]
    [InlineData(new int[0], null, "balanca-acougue", DeviceCategory.Scale)]
    [InlineData(new[] { 80 }, null, null, DeviceCategory.Other)]
    [InlineData(new[] { 80 }, "APC Web/SNMP Management Card (Smart-UPS 1500)", null, DeviceCategory.Ups)]
    [InlineData(new[] { 5000, 445 }, "Linux DiskStation", null, DeviceCategory.Storage)]
    [InlineData(new[] { 80 }, null, "nvr-matriz", DeviceCategory.Recorder)]
    public void Suggests_category(int[] ports, string? descr, string? host, DeviceCategory expected) =>
        Assert.Equal(expected, Discovery.Suggest(ports, descr, host));
}

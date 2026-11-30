using NetMap.Shared;

namespace NetMap.Tests;

public class StatusRulesTests
{
    [Fact]
    public void Hysteresis_needs_three_failures_to_go_down_and_two_successes_to_come_back()
    {
        var h = new Hysteresis(3, 2);
        Assert.True(h.Record(true));
        Assert.True(h.IsUp);

        Assert.False(h.Record(false));
        Assert.False(h.Record(false));
        Assert.True(h.IsUp);
        Assert.True(h.Record(false));
        Assert.False(h.IsUp);

        Assert.False(h.Record(true));
        Assert.False(h.IsUp);
        Assert.True(h.Record(true));
        Assert.True(h.IsUp);
    }

    [Fact]
    public void Hysteresis_single_failure_between_successes_does_not_flap()
    {
        var h = new Hysteresis(3, 2);
        h.Record(true);
        h.Record(false); h.Record(false); h.Record(true); h.Record(false); h.Record(false);
        Assert.True(h.IsUp);
    }

    [Fact]
    public void QualityWindow_computes_loss_and_latency()
    {
        var w = new QualityWindow(4);
        w.Add(10); w.Add(null); w.Add(30); w.Add(null);
        Assert.Equal(50, w.LossPercent);
        Assert.Equal(20, w.AvgLatencyMs);
        w.Add(20); // descarta o primeiro (10)
        Assert.Equal(50, w.LossPercent);
        Assert.Equal(25, w.AvgLatencyMs);
    }

    [Fact]
    public void Devices_behind_a_down_gateway_are_unreachable()
    {
        Assert.Equal(DeviceStatus.Unreachable, SiteRules.Effective(DeviceStatus.Down, false, DeviceStatus.Down));
        Assert.Equal(DeviceStatus.Down, SiteRules.Effective(DeviceStatus.Down, true, DeviceStatus.Down));
        Assert.Equal(DeviceStatus.Down, SiteRules.Effective(DeviceStatus.Down, false, DeviceStatus.Up));
    }

    [Fact]
    public void Site_status_is_linkdown_warning_or_ok()
    {
        Assert.Equal(SiteStatus.LinkDown, SiteRules.Site(DeviceStatus.Down, [DeviceStatus.Unreachable]));
        Assert.Equal(SiteStatus.Warning, SiteRules.Site(DeviceStatus.Up, [DeviceStatus.Up, DeviceStatus.Degraded]));
        Assert.Equal(SiteStatus.Ok, SiteRules.Site(DeviceStatus.Up, [DeviceStatus.Up, DeviceStatus.Up]));
    }

    [Fact]
    public void Printer_error_bits_are_decoded()
    {
        var alerts = PrinterErrors.Decode([0x44, 0x00]); // sem papel + atolado
        Assert.Equal(["Sem papel", "Papel atolado"], alerts);
        Assert.Empty(PrinterErrors.Decode([0x00]));
        Assert.Contains("Bandeja de entrada vazia", PrinterErrors.Decode([0x00, 0x04]));
    }
}

public class HostValidationTests
{
    [Theory]
    [InlineData("10.0.0.1", true)]
    [InlineData("192.168.255.254", true)]
    [InlineData("10.0.0.999", false)]
    [InlineData("10.1", false)]
    [InlineData("impressora01.empresa.local", true)]
    [InlineData("SW-RECIFE-01", true)]
    [InlineData("fe80::1", true)]
    [InlineData("", false)]
    [InlineData("tem espaço", false)]
    [InlineData("1.2.3.4.5", false)]
    public void Validates_device_addresses(string value, bool ok) =>
        Assert.Equal(ok, NetMap.Shared.HostValidation.IsValidTarget(value));
}

using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

public class ServerLogicTests
{
    private static readonly Guid T = Guid.NewGuid();
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void Collapse_keeps_only_latest_state_per_subject()
    {
        var events = new List<NotifyEvent>
        {
            new(T, NotifyKind.LinkDown, "Recife", "LINK FORA – Recife", "x", Now),
            new(T, NotifyKind.LinkUp, "Recife", "Link normalizado – Recife", "y", Now.AddSeconds(5)),
            new(T, NotifyKind.LinkDown, "Natal", "LINK FORA – Natal", "z", Now),
        };
        var result = NotificationDispatcher.Collapse(events);
        Assert.Equal(2, result.Count);
        Assert.Equal(NotifyKind.LinkDown, result[0].Kind); // problemas primeiro
        Assert.Contains(result, e => e.Kind == NotifyKind.LinkUp && e.SiteName == "Recife");
    }

    [Fact]
    public void Collapse_drops_device_alerts_when_the_site_link_is_reported()
    {
        var events = new List<NotifyEvent>
        {
            new(T, NotifyKind.DeviceDown, "Recife", "Equipamento crítico fora", "SRV", Now, "dev1"),
            new(T, NotifyKind.LinkDown, "Recife", "LINK FORA – Recife", "x", Now),
            new(T, NotifyKind.DeviceDown, "Natal", "Equipamento crítico fora", "SW", Now, "dev2"),
        };
        var result = NotificationDispatcher.Collapse(events);
        Assert.Equal(2, result.Count);
        Assert.DoesNotContain(result, e => e.Subject == "dev1");
    }

    [Fact]
    public void Subject_summarizes_multiple_events()
    {
        var events = new List<NotifyEvent>
        {
            new(T, NotifyKind.LinkDown, "A", "LINK FORA – A", "", Now),
            new(T, NotifyKind.LinkUp, "B", "Link normalizado – B", "", Now),
        };
        Assert.StartsWith("🔴 1 problema", NotificationDispatcher.BuildSubject(events));
        Assert.Equal("🔴 LINK FORA – A", NotificationDispatcher.BuildSubject([events[0]]));
    }

    [Theory]
    [InlineData("IMP-RECIFE-FIN", new string[0], DeviceCategory.Printer)]
    [InlineData("SW-NATAL-01", new[] { "HP Comware HH3C by SNMP" }, DeviceCategory.Switch)]
    [InlineData("FW-MATRIZ", new[] { "FortiGate by SNMP" }, DeviceCategory.Firewall)]
    [InlineData("Link Vivo Recife", new[] { "ICMP Ping" }, DeviceCategory.Link)]
    [InlineData("SRV-AD01", new[] { "Windows by Zabbix agent" }, DeviceCategory.Server)]
    [InlineData("qualquer", new[] { "ICMP Ping" }, DeviceCategory.Other)]
    public void Zabbix_category_guess(string name, string[] templates, DeviceCategory expected) =>
        Assert.Equal(expected, ZabbixClient.GuessCategory(name, templates, null));

    [Fact]
    public void Duration_format_is_friendly()
    {
        Assert.Equal("12 min", Format.Duration(TimeSpan.FromMinutes(12.5)));
        Assert.Equal("2 h 05 min", Format.Duration(TimeSpan.FromMinutes(125)));
        Assert.Equal("30 s", Format.Duration(TimeSpan.FromSeconds(30)));
    }
}

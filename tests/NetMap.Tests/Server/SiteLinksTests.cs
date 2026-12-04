using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

public class SiteLinksTests
{
    private static readonly Guid Site = Guid.NewGuid();

    private static Device Link(string name, LinkRole role = LinkRole.Primary, bool enabled = true) =>
        new() { SiteId = Site, Name = name, IsLink = true, LinkRole = role, Enabled = enabled };

    [Fact]
    public void Primary_is_first_primary_by_name_else_first_link()
    {
        var b = Link("B"); var a = Link("A", LinkRole.Backup); var c = Link("C");
        var links = new SiteLinks([a, c, b], _ => true);
        Assert.Equal(b.Id, links.PrimaryLinkId(Site));
        Assert.Equal([b.Id, c.Id, a.Id], links.LinksOf(Site).Select(d => d.Id));

        var onlyBackups = new SiteLinks([Link("Z", LinkRole.Backup), a], _ => true);
        Assert.Equal(a.Id, onlyBackups.PrimaryLinkId(Site));
        Assert.Null(onlyBackups.PrimaryLinkId(Guid.NewGuid()));
    }

    [Fact]
    public void Only_monitored_links_are_combined()
    {
        var up = Link("A"); var off = Link("B", enabled: false);
        var links = new SiteLinks([up, off, new Device { SiteId = Site, Name = "PC" }], d => d.Enabled);
        Assert.Equal([up.Id], links.LinksOf(Site).Select(d => d.Id));
        Assert.True(links.IsLink(off.Id)); // continua sendo link (cadastro), só não entra no combinado
        Assert.Equal(2, links.AllLinksOf(Site).Count);

        Assert.Equal(DeviceStatus.Down, links.Combined(Site, _ => DeviceStatus.Down));
        Assert.Equal(DeviceStatus.Unknown, links.Combined(Site, _ => null));
        Assert.Null(links.Combined(Guid.NewGuid(), _ => DeviceStatus.Down));
    }

    [Fact]
    public void Single_link_combined_equals_its_status()
    {
        var l = Link("A");
        var links = new SiteLinks([l], _ => true);
        foreach (var s in new[] { DeviceStatus.Up, DeviceStatus.Degraded, DeviceStatus.Down, DeviceStatus.Unknown })
            Assert.Equal(s, links.Combined(Site, _ => s));
    }
}

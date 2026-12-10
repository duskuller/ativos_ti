using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

/// <summary>"Mudar tipo" de vários equipamentos de uma vez (lista de Equipamentos).</summary>
public class DeviceTypeChangeTests
{
    private static Device Phone() => new()
    {
        Name = "Telefones IP 1", Ip = "192.168.1.1", Category = DeviceCategory.IpPhone,
        TcpPort = CategoryInfo.DefaultTcpPort(DeviceCategory.IpPhone), Method = CheckMethod.Auto,
    };

    [Fact]
    public void Changing_type_swaps_the_default_port_and_leaves_the_company_group()
    {
        var d = Phone();
        d.GroupId = Guid.NewGuid();
        DeviceTypeChange.Apply(d, DeviceCategory.Desktop, null);
        Assert.Equal(DeviceCategory.Desktop, d.Category);
        Assert.Null(d.TcpPort);   // 5060 era só o padrão do telefone
        Assert.Null(d.GroupId);   // escolheu um tipo: deixa de aparecer no grupo
    }

    [Fact]
    public void Port_typed_by_hand_is_kept()
    {
        var d = Phone();
        d.TcpPort = 8443;
        DeviceTypeChange.Apply(d, DeviceCategory.Desktop, null);
        Assert.Equal(8443, d.TcpPort);
    }

    [Fact]
    public void Tcp_only_check_never_loses_its_port()
    {
        var d = Phone();
        d.Method = CheckMethod.Tcp;
        DeviceTypeChange.Apply(d, DeviceCategory.Desktop, null); // Desktop não tem porta padrão
        Assert.Equal(5060, d.TcpPort);
    }

    [Fact]
    public void Notebook_may_be_off_but_links_never()
    {
        var d = Phone();
        DeviceTypeChange.Apply(d, DeviceCategory.Notebook, null);
        Assert.True(d.MayBeOff);

        var link = Phone();
        link.IsLink = true;
        DeviceTypeChange.Apply(link, DeviceCategory.Notebook, null);
        Assert.False(link.MayBeOff);
    }

    [Fact]
    public void Choosing_a_company_group_keeps_the_type()
    {
        var d = Phone();
        var g = Guid.NewGuid();
        DeviceTypeChange.Apply(d, null, g);
        Assert.Equal(DeviceCategory.IpPhone, d.Category);
        Assert.Equal(g, d.GroupId);
    }

    [Fact]
    public void Reports_when_a_switch_stops_being_a_switch()
    {
        var sw = Phone();
        sw.Category = DeviceCategory.Switch;
        Assert.True(DeviceTypeChange.Apply(sw, DeviceCategory.Firewall, null));
        var other = Phone();
        Assert.False(DeviceTypeChange.Apply(other, DeviceCategory.Desktop, null));
    }
}

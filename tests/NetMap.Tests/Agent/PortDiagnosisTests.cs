using Lextm.SharpSnmpLib;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

public class PortDiagnosisTests
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [10101] = "Gi1/0/1", [10112] = "Gi1/0/12", [10201] = "Te1/1/1", [1] = "Vlan1",
    };
    private static readonly Dictionary<int, string> Descrs = new()
    {
        [10101] = "GigabitEthernet1/0/1", [10112] = "GigabitEthernet1/0/12", [10201] = "TenGigabitEthernet1/1/1", [1] = "Vlan1",
    };

    [Theory]
    [InlineData("Gi1/0/12", 10112)]
    [InlineData("gi1/0/12", 10112)]
    [InlineData("GigabitEthernet1/0/12", 10112)]
    [InlineData("GigabitEthernet 1/0/12", 10112)]
    [InlineData("Gig1/0/12", 10112)]
    [InlineData("Te1/1/1", 10201)]
    [InlineData("TenGigabitEthernet1/1/1", 10201)]
    [InlineData("vlan1", 1)]
    public void Finds_port_by_name_or_abbreviation(string wanted, int expected) =>
        Assert.Equal(expected, PortNameMatcher.FindIndex(wanted, Names, Descrs));

    [Theory]
    [InlineData("Gi1/0/2")]
    [InlineData("Gi1/0/1/2")]
    [InlineData("G1/0/12")] // prefixo de 1 letra é ambíguo demais
    [InlineData("")]
    public void Does_not_match_wrong_ports(string wanted) =>
        Assert.Null(PortNameMatcher.FindIndex(wanted, Names, Descrs));

    [Fact]
    public void Matches_with_only_ifdescr_available() =>
        Assert.Equal(10112, PortNameMatcher.FindIndex("Gi1/0/12", new Dictionary<int, string>(), Descrs));

    private static UplinkPort Uplink(string port) => new("10.0.0.254", new SnmpSettings("public"), port, "SW-CORE");

    private static FakeSnmp SwitchWith(int ifIndex, int operStatus)
    {
        var snmp = new FakeSnmp();
        foreach (var (i, n) in Names) snmp.Values[$"{PortDiagnoser.OidIfName}.{i}"] = new OctetString(n);
        foreach (var (i, n) in Descrs) snmp.Values[$"{PortDiagnoser.OidIfDescr}.{i}"] = new OctetString(n);
        snmp.Values[$"{PortDiagnoser.OidIfOperStatus}.{ifIndex}"] = new Integer32(operStatus);
        return snmp;
    }

    [Fact]
    public async Task Port_up_means_frozen_or_ip_changed()
    {
        var d = new PortDiagnoser(SwitchWith(10112, 1));
        Assert.Equal("Porta Gi1/0/12 do switch SW-CORE ativa, mas o equipamento não responde → provável travamento ou IP alterado",
            await d.DiagnoseAsync(Uplink("Gi1/0/12"), CancellationToken.None));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(7)]
    public async Task Port_down_means_off_or_cable(int status)
    {
        var d = new PortDiagnoser(SwitchWith(10112, status));
        Assert.Equal("Porta GigabitEthernet1/0/12 do switch SW-CORE sem link → equipamento desligado ou cabo desconectado",
            await d.DiagnoseAsync(Uplink("GigabitEthernet1/0/12"), CancellationToken.None));
    }

    [Fact]
    public async Task Numeric_port_is_used_as_ifindex_without_walking()
    {
        var snmp = SwitchWith(12, 2);
        var text = await new PortDiagnoser(snmp).DiagnoseAsync(Uplink("12"), CancellationToken.None);
        Assert.StartsWith("Porta 12 do switch SW-CORE sem link", text);
        Assert.Equal(0, snmp.Walks);
    }

    [Fact]
    public async Task Port_mapping_is_cached()
    {
        var snmp = SwitchWith(10112, 1);
        var d = new PortDiagnoser(snmp);
        await d.DiagnoseAsync(Uplink("Gi1/0/12"), CancellationToken.None);
        var walks = snmp.Walks;
        await d.DiagnoseAsync(Uplink("Gi1/0/12"), CancellationToken.None);
        Assert.Equal(walks, snmp.Walks);
    }

    [Fact]
    public async Task Falls_back_to_ifdescr_when_ifname_is_missing()
    {
        var snmp = SwitchWith(10112, 1);
        foreach (var k in snmp.Values.Keys.Where(k => k.StartsWith(PortDiagnoser.OidIfName + ".")).ToList()) snmp.Values.Remove(k);
        var text = await new PortDiagnoser(snmp).DiagnoseAsync(Uplink("Gi1/0/12"), CancellationToken.None);
        Assert.Contains("ativa", text);
    }

    [Fact]
    public async Task Ifname_timeout_means_unreachable_without_second_walk()
    {
        var snmp = SwitchWith(10112, 1);
        snmp.FailingWalks.Add(PortDiagnoser.OidIfName);
        var text = await new PortDiagnoser(snmp).DiagnoseAsync(Uplink("Gi1/0/12"), CancellationToken.None);
        Assert.Equal("Não foi possível consultar o switch SW-CORE", text);
        Assert.Equal(1, snmp.Walks);
    }

    [Fact]
    public async Task Unreachable_switch()
    {
        var d = new PortDiagnoser(new FakeSnmp { Unreachable = true });
        Assert.Equal("Não foi possível consultar o switch SW-CORE", await d.DiagnoseAsync(Uplink("Gi1/0/12"), CancellationToken.None));
        Assert.Equal("Não foi possível consultar o switch SW-CORE", await d.DiagnoseAsync(Uplink("5"), CancellationToken.None));
    }

    [Fact]
    public async Task Unknown_port_name()
    {
        var d = new PortDiagnoser(SwitchWith(10112, 1));
        Assert.Equal("Porta Gi9/9/9 não encontrada no switch SW-CORE", await d.DiagnoseAsync(Uplink("Gi9/9/9"), CancellationToken.None));
    }
}

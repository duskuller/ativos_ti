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

    // ---- nomes de vários fabricantes ----

    [Theory]
    // Cisco IOS/IOS-XE/NX-OS
    [InlineData("Fa0/5", "FastEthernet0/5", "Gi0/1|FastEthernet0/4|FastEthernet0/5")]
    [InlineData("Te1/1/2", "TenGigabitEthernet1/1/2", "GigabitEthernet1/1/2|TenGigabitEthernet1/1/2")]
    [InlineData("Eth1/10", "Ethernet1/10", "Ethernet1/1|Ethernet1/10|mgmt0")]
    [InlineData("Po1", "Port-channel1", "Port-channel1|Vlan1")]
    [InlineData("port-channel 1", "Port-channel1", "Port-channel1|Vlan1")]
    // Huawei / H3C / HPE Comware
    [InlineData("GE0/0/1", "GigabitEthernet0/0/1", "GigabitEthernet0/0/1|GigabitEthernet0/0/2|Vlanif1")]
    [InlineData("XGE0/0/1", "XGigabitEthernet0/0/1", "GigabitEthernet0/0/1|XGigabitEthernet0/0/1")]
    [InlineData("XGE1/0/49", "Ten-GigabitEthernet1/0/49", "GigabitEthernet1/0/49|Ten-GigabitEthernet1/0/49")]
    [InlineData("Te1/0/49", "Ten-GigabitEthernet1/0/49", "GigabitEthernet1/0/49|Ten-GigabitEthernet1/0/49")]
    [InlineData("BAGG1", "Bridge-Aggregation1", "GigabitEthernet1/0/1|Bridge-Aggregation1")]
    // Juniper
    [InlineData("ge0/0/1", "ge-0/0/1", "ge-0/0/0|ge-0/0/1|xe-0/1/0")]
    [InlineData("xe-0/1/0", "xe-0/1/0", "ge-0/0/1|xe-0/1/0")]
    // HP ProCurve / Aruba OS-S / Aruba CX
    [InlineData("12", "12", "1|11|12|Trk1|DEFAULT_VLAN")]
    [InlineData("A1", "A1", "A1|A2|B1")]
    [InlineData("1/1/12", "1/1/12", "1/1/1|1/1/12|vlan1")]
    [InlineData("1/12", "1/12", "1/11|1/12|2/12")]
    // MikroTik
    [InlineData("ether5", "ether5", "ether1|ether5|bridge1|vlan5")]
    [InlineData("eth5", "ether5", "ether1|ether5|bridge1|vlan5")]
    [InlineData("sfp-sfpplus1", "sfp-sfpplus1", "ether1|sfp-sfpplus1")]
    // TP-Link JetStream / Intelbras
    [InlineData("Gi1/0/12", "gigabitEthernet 1/0/12 : copper", "gigabitEthernet 1/0/11 : copper|gigabitEthernet 1/0/12 : copper")]
    [InlineData("12", "gigabitEthernet 1/0/12 : copper", "gigabitEthernet 1/0/12 : copper|gigabitEthernet 1/0/1 : copper|Vlan12")]
    [InlineData("porta 3", "Port 3", "Port 1|Port 2|Port 3|System VLAN")]
    // Cisco: "12" sozinho acha a única porta física terminada em 12 (ignora VLAN 12 e subinterface)
    [InlineData("12", "GigabitEthernet1/0/12", "GigabitEthernet1/0/12|Vlan12|GigabitEthernet1/0/1.12|TenGigabitEthernet1/1/1")]
    public void Matches_vendor_port_names(string wanted, string expected, string all)
    {
        var map = all.Split('|').Select((n, i) => (n, i)).ToDictionary(x => 100 + x.i, x => x.n);
        var idx = PortNameMatcher.FindIndex(wanted, map, new Dictionary<int, string>());
        Assert.NotNull(idx);
        Assert.Equal(expected, map[idx!.Value]);
    }

    [Theory]
    [InlineData("12", "GigabitEthernet1/0/12|GigabitEthernet2/0/12")] // empilhamento: ambíguo → não chuta
    [InlineData("Tw1/0/1", "TwoGigabitEthernet1/0/1|TwentyFiveGigE1/0/1")] // abreviação ambígua
    [InlineData("ether5", "ether1|ether2")]
    public void Ambiguous_or_missing_names_do_not_guess(string wanted, string all)
    {
        var map = all.Split('|').Select((n, i) => (n, i)).ToDictionary(x => 100 + x.i, x => x.n);
        Assert.Null(PortNameMatcher.FindIndex(wanted, map, new Dictionary<int, string>()));
    }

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
    public async Task Numeric_port_matches_unique_physical_port_number()
    {
        var snmp = SwitchWith(10112, 2);
        var text = await new PortDiagnoser(snmp).DiagnoseAsync(Uplink("12"), CancellationToken.None);
        Assert.StartsWith("Porta 12 do switch SW-CORE sem link", text);
    }

    [Fact]
    public async Task Numeric_port_falls_back_to_ifindex()
    {
        var snmp = new FakeSnmp();
        snmp.Values[$"{PortDiagnoser.OidIfDescr}.5"] = new OctetString("Slot0/5 GE");
        snmp.Values[$"{PortDiagnoser.OidIfDescr}.7"] = new OctetString("Slot0/7 GE"); // nomes não terminam em número
        snmp.Values[$"{PortDiagnoser.OidIfOperStatus}.7"] = new Integer32(2);
        var text = await new PortDiagnoser(snmp).DiagnoseAsync(Uplink("7"), CancellationToken.None);
        Assert.StartsWith("Porta 7 do switch SW-CORE sem link", text);
    }

    [Fact]
    public async Task Admin_down_port_is_reported_as_shutdown()
    {
        var snmp = SwitchWith(10112, 2);
        snmp.Values[$"{PortDiagnoser.OidIfAdminStatus}.10112"] = new Integer32(2);
        var text = await new PortDiagnoser(snmp).DiagnoseAsync(Uplink("Gi1/0/12"), CancellationToken.None);
        Assert.Equal("Porta Gi1/0/12 do switch SW-CORE desativada na configuração do switch (shutdown)", text);
    }

    [Fact]
    public async Task Renumbered_ports_after_reboot_are_detected_and_cache_refreshed()
    {
        var snmp = SwitchWith(10112, 1);
        var d = new PortDiagnoser(snmp);
        Assert.Contains("ativa", await d.DiagnoseAsync(Uplink("Gi1/0/12"), CancellationToken.None));

        // Empilhamento reiniciou: ifIndex 10112 agora é outra porta (ativa); Gi1/0/12 virou 20112 (sem link).
        snmp.Values.Clear();
        snmp.Values[$"{PortDiagnoser.OidIfName}.10112"] = new OctetString("Gi2/0/12");
        snmp.Values[$"{PortDiagnoser.OidIfOperStatus}.10112"] = new Integer32(1);
        snmp.Values[$"{PortDiagnoser.OidIfName}.20112"] = new OctetString("Gi1/0/12");
        snmp.Values[$"{PortDiagnoser.OidIfOperStatus}.20112"] = new Integer32(2);
        Assert.Contains("sem link", await d.DiagnoseAsync(Uplink("Gi1/0/12"), CancellationToken.None));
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

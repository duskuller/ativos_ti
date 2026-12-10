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
    // Porta 5060 sozinha não vence sinais de computador/servidor (área remota, compartilhamento, SSH).
    [InlineData(new[] { 3389, 445, 5060 }, null, null, DeviceCategory.Desktop)]
    [InlineData(new[] { 22, 80, 443, 5060, 8080 }, null, null, DeviceCategory.Other)]
    [InlineData(new[] { 5060, 80 }, "Yealink SIP-T46U", null, DeviceCategory.IpPhone)]
    public void Suggests_category(int[] ports, string? descr, string? host, DeviceCategory expected) =>
        Assert.Equal(expected, Discovery.Suggest(ports, descr, host));

    [Fact]
    public void Port_open_on_almost_every_host_is_treated_as_firewall_answer()
    {
        // Firewall com SIP ALG responde a 5060 por todos os IPs (caso real: todos viravam "Telefone IP").
        int[][] hosts = [[5060], [5060], [5060], [5060], [22, 80, 443, 5060, 8080], [5060], [3389, 445, 5060]];
        Assert.Equal(new[] { 5060 }, Discovery.InterceptedPorts(hosts).Order());
        Assert.Equal(DeviceCategory.Other, Discovery.Suggest([5060], null, null, Discovery.InterceptedPorts(hosts)));
        Assert.Equal(DeviceCategory.Desktop, Discovery.Suggest([3389, 445, 5060], null, null, Discovery.InterceptedPorts(hosts)));
    }

    [Fact]
    public void Few_hosts_or_mixed_network_keeps_the_port()
    {
        // Poucos equipamentos: não dá para concluir nada.
        Assert.Empty(Discovery.InterceptedPorts([[5060], [5060], [5060]]));
        // Rede mista: telefones de verdade + PCs + impressoras.
        int[][] mixed = [[5060, 80], [5060, 80], [3389, 445], [3389, 445], [9100, 80], [3389], [5060, 443]];
        Assert.Empty(Discovery.InterceptedPorts(mixed));
        // Só portas de "assinatura" de telefone entram na regra: rede só de PCs com 445 continua Desktop.
        int[][] pcs = [[445], [445], [445], [445], [445], [445]];
        Assert.Empty(Discovery.InterceptedPorts(pcs));
    }

    private static DiscoveredHost H(bool? pinged, params int[] ports) =>
        new("10.0.0.1", null, 1, ports, null, null, DeviceCategory.Other, pinged);

    [Fact]
    public void Ip_found_only_through_the_firewall_port_is_a_phantom()
    {
        var intercepted = new HashSet<int> { 5060 };
        Assert.True(Discovery.IsFirewallPhantom(H(false, 5060), intercepted));
        // Respondeu ao ping, ou tem outra porta aberta: existe de verdade.
        Assert.False(Discovery.IsFirewallPhantom(H(true, 5060), intercepted));
        Assert.False(Discovery.IsFirewallPhantom(H(false, 5060, 80), intercepted));
        // Agente antigo (não informa o ping): na dúvida, mostra.
        Assert.False(Discovery.IsFirewallPhantom(H(null, 5060), intercepted));
        // Sem porta interceptada na varredura, nada é escondido.
        Assert.False(Discovery.IsFirewallPhantom(H(false, 5060), new HashSet<int>()));
        // Achado só por porta recusada (sem portas abertas): não é coisa do firewall.
        Assert.False(Discovery.IsFirewallPhantom(H(false), intercepted));
    }
}

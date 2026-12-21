using Lextm.SharpSnmpLib;
using Microsoft.Extensions.Logging.Abstractions;
using NetMap.Agent;
using NetMap.Agent.Checkers;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

public class TrafficTests
{
    private static readonly SnmpSettings Snmp = new("public");
    private const string IfName = PortDiagnoser.OidIfName;

    private static FakeSnmp Firewall(ulong inOctets, ulong outOctets, bool hc = true)
    {
        var s = new FakeSnmp();
        s.Values[$"{IfName}.1"] = new OctetString("port1");
        s.Values[$"{IfName}.2"] = new OctetString("wan1");
        s.Values[$"{InterfaceLister.OidIfAlias}.2"] = new OctetString("Vivo 200M");
        s.Values[$"{TrafficProbe.IfHighSpeed}.2"] = new Gauge32(1000);
        s.Values[$"{PortDiagnoser.OidIfOperStatus}.1"] = new Integer32(2);
        s.Values[$"{PortDiagnoser.OidIfOperStatus}.2"] = new Integer32(1);
        Set(s, inOctets, outOctets, hc);
        return s;
    }

    private static void Set(FakeSnmp s, ulong inOctets, ulong outOctets, bool hc = true)
    {
        if (hc)
        {
            s.Values[$"{TrafficProbe.IfHcInOctets}.2"] = new Counter64(inOctets);
            s.Values[$"{TrafficProbe.IfHcOutOctets}.2"] = new Counter64(outOctets);
        }
        else
        {
            s.Values[$"{TrafficProbe.IfInOctets}.2"] = new Counter32((uint)inOctets);
            s.Values[$"{TrafficProbe.IfOutOctets}.2"] = new Counter32((uint)outOctets);
        }
    }

    [Fact]
    public async Task Probe_acha_a_porta_pelo_nome_e_le_contadores_de_64_bits()
    {
        var snmp = Firewall(1000, 2000);
        var c = await new TrafficProbe(snmp).ReadAsync(new TrafficSource("10.0.0.1", Snmp, "WAN1"), CancellationToken.None);
        Assert.Equal(2, c.Index);
        Assert.Equal("wan1", c.Name);
        Assert.True(c.Counter64);
        Assert.Equal(1000UL, c.InOctets);
        Assert.Equal(2000UL, c.OutOctets);
        Assert.Equal(1000, c.SpeedMbps);
    }

    [Fact]
    public async Task Probe_usa_contadores_de_32_bits_quando_nao_ha_64()
    {
        var snmp = Firewall(500, 600, hc: false);
        var c = await new TrafficProbe(snmp).ReadAsync(new TrafficSource("10.0.0.1", Snmp, "wan1"), CancellationToken.None);
        Assert.False(c.Counter64);
        Assert.Equal(500UL, c.InOctets);
    }

    [Fact]
    public async Task Probe_porta_inexistente_lanca_erro()
    {
        var snmp = Firewall(1, 1);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new TrafficProbe(snmp).ReadAsync(new TrafficSource("10.0.0.1", Snmp, "wan9"), CancellationToken.None));
    }

    [Fact]
    public async Task Probe_relê_a_tabela_quando_a_porta_foi_renumerada()
    {
        var snmp = Firewall(1, 1);
        var probe = new TrafficProbe(snmp);
        var src = new TrafficSource("10.0.0.1", Snmp, "wan1");
        await probe.ReadAsync(src, CancellationToken.None);
        // Reiniciou: wan1 virou ifIndex 7.
        snmp.Values.Remove($"{IfName}.2");
        snmp.Values[$"{IfName}.7"] = new OctetString("wan1");
        snmp.Values[$"{TrafficProbe.IfHcInOctets}.7"] = new Counter64(9);
        snmp.Values[$"{TrafficProbe.IfHcOutOctets}.7"] = new Counter64(9);
        var c = await probe.ReadAsync(src, CancellationToken.None);
        Assert.Equal(7, c.Index);
    }

    [Fact]
    public async Task Lista_de_portas_com_descricao_velocidade_e_estado()
    {
        var snmp = Firewall(1, 1);
        var list = await new InterfaceLister(snmp).ListAsync(A.Device("FW", "10.0.0.1", DeviceCategory.Firewall, snmp: Snmp), CancellationToken.None);
        Assert.Equal(2, list.Count);
        Assert.Equal(new NetInterface(1, "port1", null, null, false), list[0]);
        Assert.Equal(new NetInterface(2, "wan1", "Vivo 200M", 1000, true), list[1]);
    }

    [Fact]
    public void Tracker_calcula_a_taxa_entre_duas_leituras()
    {
        var src = new TrafficSource("10.0.0.1", Snmp, "wan1");
        var d = A.Device("Link Vivo", "200.0.0.1", DeviceCategory.Link, gateway: true) with { Traffic = src };
        var t = new DeviceTracker(d, A.Config(d), A.T0);
        t.Record(CheckResult.Ok(5), A.T0);
        t.Record(CheckResult.Ok(5), A.T0);
        Assert.True(t.IsReachable);

        t.SetTraffic(new TrafficCounters(2, "wan1", 0, 0, true, 1000), A.T0);
        Assert.Null(t.Details?.Traffic); // 1ª leitura: só guarda
        // 60 s: 1.410.000.000 bytes in (188 Mb/s), 345.000.000 out (46 Mb/s)
        t.SetTraffic(new TrafficCounters(2, "wan1", 1_410_000_000, 345_000_000, true, 1000), A.T0.AddSeconds(60));
        var tr = t.Details!.Traffic!;
        Assert.Equal(188, tr.InMbps, 1);
        Assert.Equal(46, tr.OutMbps, 1);
        Assert.Equal("wan1", tr.Interface);
        Assert.Equal(A.T0.AddSeconds(60), tr.At);

        // Contador voltou atrás (reinício): mantém a última taxa, recomeça a contagem.
        t.SetTraffic(new TrafficCounters(2, "wan1", 10, 10, true, 1000), A.T0.AddSeconds(120));
        Assert.Equal(A.T0.AddSeconds(60), t.Details!.Traffic!.At);

        // 3 falhas seguidas: descarta.
        t.TrafficPollFailed(A.T0.AddSeconds(180));
        t.TrafficPollFailed(A.T0.AddSeconds(240));
        Assert.NotNull(t.Details!.Traffic);
        t.TrafficPollFailed(A.T0.AddSeconds(300));
        Assert.Null(t.Details?.Traffic);
    }

    [Fact]
    public async Task Engine_le_trafego_a_cada_minuto_e_junta_a_lista_de_portas()
    {
        var time = new ManualTime(A.T0);
        var snmp = Firewall(0, 0);
        var fw = A.Device("FW", "10.0.0.1", DeviceCategory.Firewall, snmp: Snmp) with { ListInterfaces = true };
        var link = A.Device("Link Vivo", "200.0.0.1", DeviceCategory.Link, gateway: true) with
        {
            Traffic = new TrafficSource("10.0.0.1", Snmp, "wan1"),
        };
        var e = new MonitorEngine(new FakeChecker(), new FakePrinterProbe(), new FakePortDiagnoser(), new FakeTcp(),
            new FakeResourceProbe(), new FakeSensorProbe(), A.Options(), time, NullLogger<MonitorEngine>.Instance, null,
            new TrafficProbe(snmp, time), new InterfaceLister(snmp));
        e.ApplyConfig(A.Config(fw, link));

        for (var i = 0; i < 13; i++) // 65 s
        {
            Set(snmp, (ulong)(i * 5 * 125_000), 0); // 1 Mb/s de entrada
            await e.RunCycleAsync(CancellationToken.None);
            await e.WaitForBackgroundAsync();
            time.Advance(TimeSpan.FromSeconds(5));
        }
        var tr = e.Get(link.Id)!.Details!.Traffic!;
        Assert.Equal(1, tr.InMbps, 1);
        Assert.Equal(0, tr.OutMbps);

        var ifs = e.TakeInterfaces();
        Assert.NotNull(ifs);
        Assert.Equal(fw.Id, Assert.Single(ifs!.Devices).DeviceId);
        Assert.Null(e.TakeInterfaces()); // já entregue
    }
}

using NetMap.Server.Endpoints;
using NetMap.Shared;
using Xunit;

namespace NetMap.Tests;

public class TrafficRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Taxa_em_megabits_por_segundo()
    {
        // 75 MB em 60 s = 10 Mb/s
        Assert.Equal(10, TrafficRules.RateMbps(1_000, 1_000 + 75_000_000, 60, counter64: true)!.Value, 3);
        Assert.Equal(0, TrafficRules.RateMbps(5, 5, 60, true));
    }

    [Fact]
    public void Contador_de_32_bits_que_virou_conta_a_volta()
    {
        ulong max = uint.MaxValue;
        var r = TrafficRules.RateMbps(max - 999, 7_499_000, 60, counter64: false);
        Assert.Equal(1, r!.Value, 3); // (1000 + 7_499_000) bytes * 8 / 60 s
    }

    [Fact]
    public void Contador_de_64_bits_que_voltou_atras_e_reinicio_sem_taxa()
    {
        Assert.Null(TrafficRules.RateMbps(10_000, 5, 60, counter64: true));
        Assert.Null(TrafficRules.RateMbps(0, 5, 0, true));
        Assert.Null(TrafficRules.RateMbps(0, 5, -3, true));
    }

    [Fact]
    public void Taxa_absurda_e_descartada()
    {
        // 1 TB em 1 s: leitura quebrada, não um link de 8 Tb/s.
        Assert.Null(TrafficRules.RateMbps(0, 1_000_000_000_000, 1, true));
    }

    [Theory]
    [InlineData(188, 200, 94)]
    [InlineData(0, 200, 0)]
    [InlineData(250, 200, 125)]
    [InlineData(10, 0, null)]
    [InlineData(10, null, null)]
    public void Percentual_da_velocidade_contratada(double mbps, int? contracted, int? expected) =>
        Assert.Equal(expected, TrafficRules.Percent(mbps, contracted));

    [Fact]
    public void Cheio_so_depois_de_10_minutos_acima_de_90()
    {
        var s = TrafficAlertState.Normal;
        (s, var e) = TrafficRules.Evaluate(s, 95, T0);
        Assert.Equal(TrafficEvent.None, e);
        Assert.Equal(T0, s.AboveSince);
        (s, e) = TrafficRules.Evaluate(s, 92, T0.AddMinutes(9));
        Assert.Equal(TrafficEvent.None, e);
        (s, e) = TrafficRules.Evaluate(s, 91, T0.AddMinutes(10));
        Assert.Equal(TrafficEvent.Full, e);
        Assert.True(s.Full);
        // Continua cheio: não repete o aviso.
        (s, e) = TrafficRules.Evaluate(s, 99, T0.AddMinutes(30));
        Assert.Equal(TrafficEvent.None, e);
    }

    [Fact]
    public void Queda_abaixo_de_90_antes_dos_10_minutos_zera_a_contagem()
    {
        var s = TrafficAlertState.Normal;
        (s, _) = TrafficRules.Evaluate(s, 95, T0);
        (s, _) = TrafficRules.Evaluate(s, 80, T0.AddMinutes(5));
        Assert.Null(s.AboveSince);
        (s, var e) = TrafficRules.Evaluate(s, 95, T0.AddMinutes(11));
        Assert.Equal(TrafficEvent.None, e);
        Assert.Equal(T0.AddMinutes(11), s.AboveSince);
    }

    [Fact]
    public void Normaliza_so_abaixo_de_75()
    {
        var s = new TrafficAlertState(T0, true);
        (s, var e) = TrafficRules.Evaluate(s, 80, T0.AddMinutes(1));
        Assert.Equal(TrafficEvent.None, e);
        Assert.True(s.Full);
        (s, e) = TrafficRules.Evaluate(s, 74, T0.AddMinutes(2));
        Assert.Equal(TrafficEvent.Normal, e);
        Assert.False(s.Full);
        Assert.Null(s.AboveSince);
    }

    [Fact]
    public void Sem_leitura_nao_muda_nada()
    {
        var s = new TrafficAlertState(T0, false);
        var (n, e) = TrafficRules.Evaluate(s, null, T0.AddMinutes(20));
        Assert.Equal(s, n);
        Assert.Equal(TrafficEvent.None, e);
    }

    [Theory]
    [InlineData(188.4, "188 Mb/s")]
    [InlineData(3.25, "3,3 Mb/s")]
    [InlineData(0.04, "0 Mb/s")]
    [InlineData(1250, "1,25 Gb/s")]
    public void Formato_em_portugues(double mbps, string text) => Assert.Equal(text, TrafficRules.FormatMbps(mbps));

    [Fact]
    public void Servidor_nao_descarta_leituras_snmp_do_agente()
    {
        var at = T0;
        var details = new DeviceDetails(
            Services: [new ServiceStatus("SQL", 1433, true, 2)],
            Resources: new ResourceUsage(10, 20, [new DiskUsage("C:", 50, 100)], at),
            Power: new PowerStatus(false, "Normal", 100, 40, null),
            TemperatureC: 25,
            System: new DeviceSystemInfo("RouterOS 7.1", "RB4011", "7.1", at),
            Traffic: new LinkTraffic(188, 46, 1000, "ether1", at));
        var r = new DeviceReading(Guid.NewGuid(), DeviceStatus.Up, null, 1, 0, at, details);
        var d = AgentEndpoints.Sanitize(r).Details!;
        Assert.Single(d.Services!);
        Assert.NotNull(d.Resources);
        Assert.NotNull(d.Power);
        Assert.Equal(25, d.TemperatureC);
        Assert.Equal("7.1", d.System!.Firmware);
        Assert.Equal(188, d.Traffic!.InMbps);
    }

    [Fact]
    public void Trafego_invalido_vindo_do_agente_e_descartado()
    {
        var bad = new DeviceDetails(Traffic: new LinkTraffic(double.NaN, -1, null, new string('x', 500), T0));
        var r = new DeviceReading(Guid.NewGuid(), DeviceStatus.Up, null, 1, 0, T0, bad);
        Assert.Null(AgentEndpoints.Sanitize(r).Details!.Traffic);
        var longName = new DeviceDetails(Traffic: new LinkTraffic(1, 2, 100, new string('x', 500), T0));
        Assert.Equal(80, AgentEndpoints.Sanitize(r with { Details = longName }).Details!.Traffic!.Interface!.Length);
    }
}

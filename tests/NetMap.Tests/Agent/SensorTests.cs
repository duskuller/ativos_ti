using Lextm.SharpSnmpLib;
using NetMap.Agent;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

public class SensorTests
{
    private readonly ManualTime _time = new(A.T0);
    private readonly FakeChecker _checker = new();
    private readonly FakeSensorProbe _sensor = new();

    private static readonly SensorSettings Ups = new(SensorKind.Ups);
    private static readonly SensorSettings Temp = new(SensorKind.Temperature, "1.3.6.1.4.1.9999.1.0", 10, WarnAbove: 32, CriticalAbove: 40);

    private MonitorEngine Engine() => EngineFactory.Create(_checker, _time, sensor: _sensor);

    // Categoria "Other" de propósito: o agente não depende do tipo para ler o sensor.
    private static AgentDevice Device(SensorSettings s) =>
        A.Device("sensor", "10.0.0.20", DeviceCategory.Other, snmp: new SnmpSettings("public")) with { Sensor = s };

    private async Task Poll(MonitorEngine e, int polls = 1)
    {
        for (var i = 0; i < polls * 6; i++) // 6 ciclos de 5 s = uma leitura a cada 30 s
        {
            await e.RunCycleAsync(CancellationToken.None);
            await e.WaitForBackgroundAsync();
            _time.Advance(TimeSpan.FromSeconds(5));
        }
    }

    private static SensorReading Power(bool onBattery, int charge = 100, int? minutes = 60, string status = SensorState.BatteryNormal) =>
        new(new PowerStatus(onBattery, status, charge, minutes, onBattery ? 120 : null), null);

    private static SensorReading Celsius(double c) => new(null, c);

    [Fact]
    public async Task Ups_on_battery_goes_down_after_two_polls_and_ignores_a_blip()
    {
        var d = Device(Ups);
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        _sensor.Reading = Power(false);
        await Poll(e);
        var t = e.Get(d.Id)!;
        Assert.Equal(DeviceStatus.Up, t.Status);
        Assert.False(t.Details!.Power!.OnBattery);

        _sensor.Reading = Power(true, 78, 23);
        await Poll(e);
        Assert.Equal(DeviceStatus.Up, t.Status); // uma leitura só: pode ser piscada
        Assert.True(t.Details!.Power!.OnBattery);
        _sensor.Reading = Power(false);
        await Poll(e);
        Assert.Equal(DeviceStatus.Up, t.Status);

        _sensor.Reading = Power(true, 78, 23);
        await Poll(e, 2);
        Assert.Equal(DeviceStatus.Down, t.Status);
        Assert.Equal("Nobreak na bateria (queda de energia) · 78% · 23 min", t.Reason);
        Assert.False(t.IsDown); // o nobreak responde: não é queda de rede

        _sensor.Reading = Power(false, 70);
        await Poll(e);
        Assert.Equal(DeviceStatus.Down, t.Status);
        Assert.StartsWith("Nobreak na bateria", t.Reason);
        await Poll(e);
        Assert.Equal(DeviceStatus.Up, t.Status);
    }

    [Fact]
    public async Task Ups_low_battery_is_down_and_low_charge_on_mains_is_degraded()
    {
        var d = Device(Ups);
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        _sensor.Reading = Power(false, 25);
        await Poll(e);
        var t = e.Get(d.Id)!;
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        Assert.Equal("Bateria do nobreak em 25%", t.Reason);

        _sensor.Reading = Power(false, 32);
        await Poll(e);
        Assert.Equal(DeviceStatus.Degraded, t.Status); // sai só com 35 %
        _sensor.Reading = Power(false, 35);
        await Poll(e);
        Assert.Equal(DeviceStatus.Up, t.Status);

        _sensor.Reading = Power(false, 12, null, SensorState.BatteryLow);
        await Poll(e, 2);
        Assert.Equal(DeviceStatus.Down, t.Status);
        Assert.Equal("Bateria baixa · 12%", t.Reason);
    }

    [Fact]
    public async Task Change_detection_ignores_numbers_but_not_battery_state()
    {
        var d = Device(Ups);
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        _sensor.Reading = Power(false, 100, 60);
        await Poll(e);
        MonitorEngine.MarkSent(e.BuildSnapshot());

        _sensor.Reading = Power(false, 98, 55);
        await Poll(e);
        Assert.Null(e.BuildChanges());

        _sensor.Reading = Power(true, 98, 55);
        await Poll(e);
        var r = Assert.Single(e.BuildChanges()!.Report.Readings); // ainda Up, mas OnBattery mudou
        Assert.True(r.Details!.Power!.OnBattery);
    }

    [Fact]
    public async Task Temperature_warn_critical_and_exit_hysteresis_with_decimal_comma()
    {
        var d = Device(Temp);
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        _sensor.Reading = Celsius(33);
        await Poll(e);
        var t = e.Get(d.Id)!;
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        Assert.Equal("Temperatura 33 °C (atenção ≥ 32 °C)", t.Reason);
        Assert.Equal(33, t.Details!.TemperatureC);

        _sensor.Reading = Celsius(41.5);
        await Poll(e);
        Assert.Equal(DeviceStatus.Down, t.Status);
        Assert.Equal("Temperatura 41,5 °C (crítico ≥ 40 °C)", t.Reason);

        _sensor.Reading = Celsius(39.2);
        await Poll(e);
        Assert.Equal(DeviceStatus.Down, t.Status); // sai do crítico só abaixo de 39
        _sensor.Reading = Celsius(38.9);
        await Poll(e);
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        _sensor.Reading = Celsius(31.4);
        await Poll(e);
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        _sensor.Reading = Celsius(30.9);
        await Poll(e);
        Assert.Equal(DeviceStatus.Up, t.Status);
        Assert.Equal(30.9, t.Details!.TemperatureC);
    }

    [Fact]
    public async Task Snmp_failure_keeps_status_then_drops_reading_and_never_marks_down()
    {
        var d = Device(Temp);
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        _sensor.Reading = Celsius(35);
        await Poll(e);
        var t = e.Get(d.Id)!;
        Assert.Equal(DeviceStatus.Degraded, t.Status);

        _sensor.Reading = null;
        await Poll(e);
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        Assert.Equal(35, t.Details!.TemperatureC);
        await Poll(e);
        Assert.Equal(DeviceStatus.Up, t.Status);
        Assert.Null(t.Details);
    }

    [Fact]
    public async Task Temperature_without_oid_is_not_polled()
    {
        var d = Device(new SensorSettings(SensorKind.Temperature, WarnAbove: 30));
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        _sensor.Reading = Celsius(50);
        await Poll(e);
        Assert.Equal(0, _sensor.Calls);
        Assert.Equal(DeviceStatus.Up, e.Get(d.Id)!.Status);
    }

    [Theory]
    [InlineData(41.5, "41,5")]
    [InlineData(33, "33")]
    [InlineData(22.04, "22")]
    [InlineData(-3.25, "-3,2")]
    public void Numbers_use_decimal_comma(double v, string expected) => Assert.Equal(expected, SensorState.Num(v));

    // ---- Leitura SNMP (SensorProbe) ----

    private static AgentDevice ProbeDevice(SensorSettings s) =>
        A.Device(ip: "10.0.0.30", snmp: new SnmpSettings("public")) with { Sensor = s };

    [Fact]
    public async Task Probe_reads_ups_mib_on_battery()
    {
        var snmp = new FakeSnmp { Unreachable = false };
        snmp.Values[SensorProbe.UpsBatteryStatus] = new Integer32(2);
        snmp.Values[SensorProbe.UpsSecondsOnBattery] = new Integer32(0);
        snmp.Values[SensorProbe.UpsMinutesRemaining] = new Integer32(23);
        snmp.Values[SensorProbe.UpsChargeRemaining] = new Integer32(78);
        snmp.Values[SensorProbe.UpsOutputSource] = new Integer32(5);
        var r = await new SensorProbe(snmp).ReadAsync(ProbeDevice(Ups), CancellationToken.None);
        Assert.Equal(new PowerStatus(true, "Normal", 78, 23, null), r.Power);

        snmp.Values[SensorProbe.UpsOutputSource] = new Integer32(3); // normal
        snmp.Values[SensorProbe.UpsSecondsOnBattery] = new Integer32(42);
        snmp.Values[SensorProbe.UpsBatteryStatus] = new Integer32(3);
        r = await new SensorProbe(snmp).ReadAsync(ProbeDevice(Ups), CancellationToken.None);
        Assert.Equal(new PowerStatus(true, "Bateria baixa", 78, 23, 42), r.Power);
    }

    [Fact]
    public async Task Probe_falls_back_to_apc_powernet()
    {
        var snmp = new FakeSnmp { Unreachable = false };
        snmp.Values[SensorProbe.ApcOutputStatus] = new Integer32(3);
        snmp.Values[SensorProbe.ApcBatteryCapacity] = new Gauge32(64);
        snmp.Values[SensorProbe.ApcRunTimeRemaining] = new TimeTicks(138_000); // centésimos de segundo: 1380 s = 23 min
        snmp.Values[SensorProbe.ApcBatteryStatus] = new Integer32(2);
        var r = await new SensorProbe(snmp).ReadAsync(ProbeDevice(Ups), CancellationToken.None);
        Assert.Equal(new PowerStatus(true, "Normal", 64, 23, null), r.Power);

        await Assert.ThrowsAnyAsync<Exception>(() => new SensorProbe(new FakeSnmp { Unreachable = false }).ReadAsync(ProbeDevice(Ups), CancellationToken.None));
        await Assert.ThrowsAnyAsync<Exception>(() => new SensorProbe(new FakeSnmp { Unreachable = true }).ReadAsync(ProbeDevice(Ups), CancellationToken.None));
    }

    [Fact]
    public async Task Probe_reads_temperature_with_divisor_and_text_values()
    {
        var snmp = new FakeSnmp { Unreachable = false };
        snmp.Values["1.3.6.1.4.1.9999.1.0"] = new Integer32(415);
        var r = await new SensorProbe(snmp).ReadAsync(ProbeDevice(Temp), CancellationToken.None);
        Assert.Equal(41.5, r.TemperatureC);

        snmp.Values["1.3.6.1.4.1.9999.1.0"] = new OctetString("23,5 C");
        r = await new SensorProbe(snmp).ReadAsync(ProbeDevice(Temp with { Divisor = 0 }), CancellationToken.None);
        Assert.Equal(23.5, r.TemperatureC);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            new SensorProbe(snmp).ReadAsync(ProbeDevice(Temp with { Oid = "1.3.6.1.4.1.9999.2.0" }), CancellationToken.None));
    }
}

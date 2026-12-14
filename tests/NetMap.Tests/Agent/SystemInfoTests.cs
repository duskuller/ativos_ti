using Lextm.SharpSnmpLib;
using Microsoft.Extensions.Logging.Abstractions;
using NetMap.Agent;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

internal sealed class FakeSystemProbe : ISystemInfoProbe
{
    public SystemReading? Reading { get; set; }
    public int Calls { get; private set; }
    public Task<SystemReading> ReadAsync(AgentDevice device, CancellationToken ct)
    {
        Calls++;
        return Reading is null ? throw new TimeoutException("SNMP sem resposta") : Task.FromResult(Reading);
    }
}

public class SystemInfoTests
{
    private readonly ManualTime _time = new(A.T0);
    private readonly FakeChecker _checker = new();
    private readonly FakeSystemProbe _probe = new();

    private MonitorEngine Engine() => new(_checker, new FakePrinterProbe(), new FakePortDiagnoser(), new FakeTcp(), new FakeResourceProbe(),
        new FakeSensorProbe(), A.Options(), _time, NullLogger<MonitorEngine>.Instance, _probe);

    private static AgentDevice Switch(SnmpSettings? snmp) => A.Device("SW-01", "10.0.0.2", DeviceCategory.Switch, snmp: snmp);
    private static AgentConfig Config(AgentDevice d, int? every = 3600) => A.Config(d) with { SystemInfoIntervalSeconds = every };

    private async Task Run(MonitorEngine e, TimeSpan total)
    {
        for (var t = TimeSpan.Zero; t < total; t += TimeSpan.FromSeconds(5))
        {
            await e.RunCycleAsync(CancellationToken.None);
            await e.WaitForBackgroundAsync();
            _time.Advance(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task Reads_once_per_interval_and_keeps_boot_time_stable()
    {
        var d = Switch(new SnmpSettings("public"));
        var e = Engine();
        e.ApplyConfig(Config(d));
        _probe.Reading = new SystemReading("Cisco IOS Version 15.2(4)E10", "WS-C2960X-24TS-L", null, 86_400 * 10);
        await Run(e, TimeSpan.FromSeconds(30));
        var t = e.Get(d.Id)!;
        Assert.Equal(1, _probe.Calls);
        var sys = t.Details!.System!;
        Assert.Equal("WS-C2960X-24TS-L", sys.Model);
        var boot = sys.BootAt!.Value;
        Assert.True((boot - (A.T0 - TimeSpan.FromDays(10))).Duration() < TimeSpan.FromSeconds(30));

        // 1 h depois lê de novo; tempo ligado andou junto (com 40 s de diferença): mesmo boot, sem envio novo.
        t.MarkReported(t.CreateReading()!.Value.Key);
        _probe.Reading = _probe.Reading with { UptimeSeconds = 86_400 * 10 + 3600 + 40 };
        await Run(e, TimeSpan.FromHours(1));
        Assert.Equal(2, _probe.Calls);
        Assert.Equal(boot, t.Details!.System!.BootAt);
        Assert.False(t.HasPendingChange);

        // Reiniciou (tempo ligado pequeno): novo boot e envio.
        _probe.Reading = _probe.Reading with { UptimeSeconds = 120 };
        await Run(e, TimeSpan.FromHours(1));
        Assert.True(t.Details!.System!.BootAt > boot.AddDays(9));
        Assert.True(t.HasPendingChange);
    }

    [Fact]
    public async Task Does_not_read_without_snmp_or_without_interval_and_failure_keeps_last()
    {
        var noSnmp = Switch(null);
        var e = Engine();
        e.ApplyConfig(Config(noSnmp));
        await Run(e, TimeSpan.FromSeconds(30));
        Assert.Equal(0, _probe.Calls);

        var old = Switch(new SnmpSettings("public"));
        var e2 = Engine();
        e2.ApplyConfig(Config(old, null)); // servidor antigo: não pede
        await Run(e2, TimeSpan.FromSeconds(30));
        Assert.Equal(0, _probe.Calls);

        var e3 = Engine();
        e3.ApplyConfig(Config(old, 300));
        _probe.Reading = new SystemReading("RouterOS 6.49.10", null, null, 1000);
        await Run(e3, TimeSpan.FromSeconds(30));
        _probe.Reading = null; // SNMP parou de responder
        await Run(e3, TimeSpan.FromMinutes(6));
        Assert.Equal(2, _probe.Calls);
        Assert.Equal("RouterOS 6.49.10", e3.Get(old.Id)!.Details!.System!.Description);
    }

    [Fact]
    public async Task Probe_takes_the_largest_uptime_and_first_entity_values()
    {
        var snmp = new FakeSnmp();
        snmp.Values[SystemInfoProbe.SysDescr] = new OctetString("Ubiquiti  UniFi\r\nUAP-AC-Pro 6.6.77");
        snmp.Values[SystemInfoProbe.SysUpTime] = new TimeTicks(100 * 60);                 // SNMP reiniciou há 1 min
        snmp.Values[SystemInfoProbe.HrSystemUptime] = new TimeTicks(100 * 3600);           // sistema ligado há 1 h
        snmp.Values[SystemInfoProbe.SnmpEngineTime] = new Integer32(86_400 * 600);         // 600 dias (TimeTicks já teria voltado a zero)
        snmp.Values[SystemInfoProbe.EntModelName + ".2"] = new OctetString("");
        snmp.Values[SystemInfoProbe.EntModelName + ".3"] = new OctetString("UAP-AC-Pro");
        snmp.Values[SystemInfoProbe.EntSoftwareRev + ".1"] = new OctetString("6.6.77.15382");
        var r = await new SystemInfoProbe(snmp).ReadAsync(Switch(new SnmpSettings("public")), CancellationToken.None);
        Assert.Equal("Ubiquiti UniFi UAP-AC-Pro 6.6.77", r.Description);
        Assert.Equal(86_400L * 600, r.UptimeSeconds);
        Assert.Equal("UAP-AC-Pro", r.Model);
        Assert.Equal("6.6.77.15382", r.Firmware);

        snmp.Unreachable = true;
        await Assert.ThrowsAsync<TimeoutException>(() => new SystemInfoProbe(snmp).ReadAsync(Switch(new SnmpSettings("public")), CancellationToken.None));
    }
}

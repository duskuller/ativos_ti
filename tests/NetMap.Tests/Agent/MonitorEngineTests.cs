using NetMap.Agent;
using NetMap.Agent.Checkers;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

public class MonitorEngineTests
{
    private readonly ManualTime _time = new(A.T0);
    private readonly FakeChecker _checker = new();

    private async Task Cycle(MonitorEngine e)
    {
        await e.RunCycleAsync(CancellationToken.None);
        await e.WaitForBackgroundAsync();
        _time.Advance(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Snapshot_is_sent_even_with_zero_devices()
    {
        var e = EngineFactory.Create(_checker, _time);
        e.ApplyConfig(A.Config());
        await Cycle(e);
        Assert.Null(e.BuildChanges());
        var snap = e.BuildSnapshot();
        Assert.True(snap.Report.IsFullSnapshot);
        Assert.Empty(snap.Report.Readings);
        Assert.False(string.IsNullOrEmpty(snap.Report.AgentVersion));
    }

    [Fact]
    public async Task Reports_only_changes_and_down_after_three_cycles()
    {
        var up = A.Device("up", "127.0.0.1");
        var down = A.Device("down", "10.255.255.1");
        _checker.ByIp["10.255.255.1"] = CheckResult.Fail("Sem resposta ao ping");
        var e = EngineFactory.Create(_checker, _time);
        e.ApplyConfig(A.Config(up, down));

        await Cycle(e);
        var r1 = e.BuildChanges()!;
        Assert.Single(r1.Report.Readings); // o que falha ainda é Unknown
        Assert.Equal(DeviceStatus.Up, r1.Report.Readings[0].Status);
        MonitorEngine.MarkSent(r1);

        await Cycle(e);
        Assert.Null(e.BuildChanges());
        await Cycle(e);
        var r3 = e.BuildChanges()!;
        var reading = Assert.Single(r3.Report.Readings);
        Assert.Equal(down.Id, reading.DeviceId);
        Assert.Equal(DeviceStatus.Down, reading.Status);
        Assert.Equal("Sem resposta ao ping", reading.Reason);
        Assert.Equal(100, reading.LossPercent);
        Assert.False(r3.Report.IsFullSnapshot);
    }

    [Fact]
    public async Task Unsent_changes_stay_pending_until_server_accepts()
    {
        var d = A.Device();
        var e = EngineFactory.Create(_checker, _time);
        e.ApplyConfig(A.Config(d));
        await Cycle(e);
        Assert.NotNull(e.BuildChanges()); // "falhou o envio": não marca
        await Cycle(e);
        var again = e.BuildChanges();
        Assert.NotNull(again);
        MonitorEngine.MarkSent(e.BuildSnapshot()); // snapshot aceito cobre a mudança
        Assert.Null(e.BuildChanges());
    }

    [Fact]
    public async Task New_config_keeps_state_of_existing_devices_and_removes_missing()
    {
        var a = A.Device("a", "10.0.0.1");
        var b = A.Device("b", "10.0.0.2");
        var e = EngineFactory.Create(_checker, _time);
        e.ApplyConfig(A.Config(a, b));
        await Cycle(e);
        var trackerA = e.Get(a.Id)!;
        var since = trackerA.Since;

        var c = A.Device("c", "10.0.0.3");
        e.ApplyConfig(A.Config(a with { Name = "a2" }, c));
        Assert.Same(trackerA, e.Get(a.Id));
        Assert.Equal(DeviceStatus.Up, trackerA.Status);
        Assert.Equal(since, trackerA.Since);
        Assert.Null(e.Get(b.Id));
        Assert.Equal(DeviceStatus.Unknown, e.Get(c.Id)!.Status);
    }

    [Fact]
    public async Task Port_diagnosis_runs_when_device_goes_down_and_repeats_every_minute()
    {
        var uplink = new UplinkPort("10.0.0.254", new SnmpSettings("public"), "Gi1/0/12", "SW-CORE");
        var d = A.Device(uplink: uplink);
        _checker.Default = CheckResult.Fail("Sem resposta ao ping");
        var port = new FakePortDiagnoser { Answer = "Porta Gi1/0/12 do switch SW-CORE sem link" };
        var e = EngineFactory.Create(_checker, _time, port: port);
        e.ApplyConfig(A.Config(d));

        await Cycle(e);
        await Cycle(e);
        Assert.Equal(0, port.Calls);
        await Cycle(e); // caiu
        Assert.Equal(1, port.Calls);
        var reading = Assert.Single(e.BuildChanges()!.Report.Readings);
        Assert.Equal("Porta Gi1/0/12 do switch SW-CORE sem link", reading.Details!.PortDiagnosis);

        for (var i = 0; i < 11; i++) await Cycle(e); // 55 s
        Assert.Equal(1, port.Calls);
        await Cycle(e); // 60 s
        Assert.Equal(2, port.Calls);
    }

    [Fact]
    public async Task Printer_snmp_only_when_reachable_and_failure_does_not_mark_down()
    {
        var d = A.Device(cat: DeviceCategory.Printer, snmp: new SnmpSettings("public"));
        var printer = new FakePrinterProbe(); // State null → SNMP falha
        var e = EngineFactory.Create(_checker, _time, printer: printer);
        e.ApplyConfig(A.Config(d));

        await Cycle(e);
        Assert.Equal(1, printer.Calls);
        Assert.Equal(DeviceStatus.Up, e.Get(d.Id)!.Status);

        printer.State = new PrinterState(["Papel atolado"], []);
        await Cycle(e);
        Assert.Equal(1, printer.Calls); // só a cada 60 s
        for (var i = 0; i < 11; i++) await Cycle(e);
        Assert.Equal(2, printer.Calls);
        Assert.Equal(DeviceStatus.Degraded, e.Get(d.Id)!.Status);
        Assert.Equal("Papel atolado", e.Get(d.Id)!.Reason);

        _checker.Default = CheckResult.Fail("Sem resposta (ping e porta 9100)");
        for (var i = 0; i < 20; i++) await Cycle(e);
        Assert.Equal(DeviceStatus.Down, e.Get(d.Id)!.Status);
        Assert.Equal(2, printer.Calls); // fora do ar: não consulta SNMP
    }

    [Fact]
    public async Task Slow_device_does_not_hold_the_cycle_and_is_skipped_while_busy()
    {
        var slow = A.Device("lento", "10.9.9.9");
        var fast = A.Device("rapido", "10.0.0.1");
        var checker = new BlockingChecker("10.9.9.9");
        var e = new MonitorEngine(checker, new FakePrinterProbe(), new FakePortDiagnoser(), new FakeTcp(), new FakeResourceProbe(), new FakeSensorProbe(), A.Options(), _time,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MonitorEngine>.Instance);
        e.ApplyConfig(A.Config(slow, fast) with { CheckIntervalSeconds = 1 });

        await e.RunCycleAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)); // volta em ~0,9 s
        Assert.Equal(DeviceStatus.Up, e.Get(fast.Id)!.Status);
        Assert.Equal(1, e.ChecksStillRunning);

        await e.RunCycleAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, checker.CallsFor("10.9.9.9")); // não empilha um segundo teste no lento
        Assert.Equal(2, checker.CallsFor("10.0.0.1"));

        checker.Release.SetResult(CheckResult.Ok(5));
        await e.WaitForBackgroundAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(DeviceStatus.Up, e.Get(slow.Id)!.Status);
        Assert.Equal(0, e.ChecksStillRunning);
    }

    private sealed class BlockingChecker(string slowIp) : IReachabilityChecker
    {
        private readonly Dictionary<string, int> _calls = new();
        public TaskCompletionSource<CheckResult> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CallsFor(string ip) { lock (_calls) return _calls.GetValueOrDefault(ip); }
        public Task<CheckResult> CheckAsync(AgentDevice d, CheckHint hint, CancellationToken ct)
        {
            lock (_calls) _calls[d.Ip] = _calls.GetValueOrDefault(d.Ip) + 1;
            return d.Ip == slowIp ? Release.Task : Task.FromResult(CheckResult.Ok(1));
        }
    }
}

using Lextm.SharpSnmpLib;
using NetMap.Agent;
using NetMap.Agent.Checkers;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

/// <summary>TCP falso dos serviços: resultado e latência por porta (porta ausente = sem resposta).</summary>
internal sealed class ServiceTcp : ITcpChecker
{
    public Dictionary<int, TcpOutcome> Outcome { get; } = new();
    public double Ms { get; set; } = 2;
    public Task<TcpReply> ConnectAsync(string host, int port, int timeoutMs, CancellationToken ct) =>
        Task.FromResult(Outcome.TryGetValue(port, out var o) ? new TcpReply(o, o == TcpOutcome.Open ? Ms : 1) : new TcpReply(TcpOutcome.NoAnswer));
}

public class ServerMonitoringTests
{
    private readonly ManualTime _time = new(A.T0);
    private readonly FakeChecker _checker = new();
    private readonly ServiceTcp _tcp = new();
    private readonly FakeResourceProbe _res = new();

    private static readonly ServiceCheck Sql = new("SQL Server", 1433);
    private static readonly ServiceCheck Web = new("Web", 80);

    private MonitorEngine Engine() => EngineFactory.Create(_checker, _time, tcp: _tcp, resources: _res);

    private async Task Cycle(MonitorEngine e, int times = 1)
    {
        for (var i = 0; i < times; i++)
        {
            await e.RunCycleAsync(CancellationToken.None);
            await e.WaitForBackgroundAsync();
            _time.Advance(TimeSpan.FromSeconds(5));
        }
    }

    private static AgentDevice Server(ResourceLimits? limits = null, params ServiceCheck[] services) =>
        A.Device("srv", "10.0.0.10", DeviceCategory.Server, snmp: limits is null ? null : new SnmpSettings("public")) with
        {
            Services = services.Length > 0 ? services : null,
            Resources = limits,
        };

    [Fact]
    public async Task Service_down_while_host_up_marks_device_down_with_reason()
    {
        _tcp.Outcome[1433] = TcpOutcome.Refused; // recusada = serviço parado (mesmo com TcpRefusedMeansUp)
        _tcp.Outcome[80] = TcpOutcome.Open;
        var d = Server(null, Sql, Web);
        var e = Engine();
        e.ApplyConfig(A.Config(d));

        await Cycle(e, 2);
        var t = e.Get(d.Id)!;
        Assert.Equal(DeviceStatus.Up, t.Status); // uma ou duas falhas ainda não decidem
        Assert.Equal(["Web"], t.Details!.Services!.Select(s => s.Name));

        await Cycle(e);
        Assert.Equal(DeviceStatus.Down, t.Status);
        Assert.Equal("Serviço SQL Server (porta 1433) não responde", t.Reason);
        var services = t.Details!.Services!;
        Assert.Equal(2, services.Count);
        Assert.False(services[0].Up);
        Assert.Null(services[0].LatencyMs);
        Assert.True(services[1].Up);
        Assert.Equal(2, services[1].LatencyMs);
        Assert.False(t.IsDown); // o host está no ar: diagnóstico de porta de switch não roda

        _tcp.Outcome.Remove(80);
        await Cycle(e, 3);
        Assert.Equal("Serviços SQL Server, Web não respondem", t.Reason);
    }

    [Fact]
    public async Task Service_hysteresis_ignores_a_single_blip_and_needs_two_oks_to_recover()
    {
        _tcp.Outcome[1433] = TcpOutcome.Open;
        var d = Server(null, Sql);
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        await Cycle(e);
        var t = e.Get(d.Id)!;
        Assert.Equal(DeviceStatus.Up, t.Status);

        _tcp.Outcome[1433] = TcpOutcome.NoAnswer;
        await Cycle(e, 2);
        _tcp.Outcome[1433] = TcpOutcome.Open;
        await Cycle(e);
        Assert.Equal(DeviceStatus.Up, t.Status);
        Assert.True(t.Details!.Services![0].Up);

        _tcp.Outcome[1433] = TcpOutcome.NoAnswer;
        await Cycle(e, 3);
        Assert.Equal(DeviceStatus.Down, t.Status);
        _tcp.Outcome[1433] = TcpOutcome.Open;
        await Cycle(e);
        Assert.Equal(DeviceStatus.Down, t.Status);
        await Cycle(e);
        Assert.Equal(DeviceStatus.Up, t.Status);
        Assert.Null(t.Reason);
    }

    [Fact]
    public async Task Unreachable_host_is_normal_down_without_service_list()
    {
        _tcp.Outcome[1433] = TcpOutcome.Open;
        var d = Server(null, Sql);
        _checker.Default = CheckResult.Fail("Sem resposta ao ping");
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        await Cycle(e, 3);
        var t = e.Get(d.Id)!;
        Assert.Equal(DeviceStatus.Down, t.Status);
        Assert.Equal("Sem resposta ao ping", t.Reason);
        Assert.Null(t.Details);
    }

    [Fact]
    public async Task Service_flip_triggers_report_but_latency_change_does_not()
    {
        _tcp.Outcome[1433] = TcpOutcome.Open;
        var d = Server(null, Sql);
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        await Cycle(e);
        MonitorEngine.MarkSent(e.BuildChanges()!);

        _tcp.Ms = 250;
        await Cycle(e);
        Assert.Null(e.BuildChanges());
        Assert.Equal(250, e.Get(d.Id)!.Details!.Services![0].LatencyMs); // snapshot leva a latência nova

        _tcp.Outcome[1433] = TcpOutcome.Refused;
        await Cycle(e, 3);
        var r = Assert.Single(e.BuildChanges()!.Report.Readings);
        Assert.Equal(DeviceStatus.Down, r.Status);
        Assert.False(r.Details!.Services![0].Up);
    }

    private static ResourceUsage Usage(double disk, double cpu = 10, double mem = 40) =>
        new(cpu, mem, [new DiskUsage("C:", disk, 500)], A.T0);

    [Fact]
    public async Task Resources_over_limit_degrade_and_exit_with_hysteresis()
    {
        var d = Server(new ResourceLimits(90, 90, 90));
        _res.Usage = Usage(93, cpu: 95);
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        await Cycle(e);
        var t = e.Get(d.Id)!;
        Assert.Equal(1, _res.Calls);
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        Assert.Equal("Disco C: 93% · CPU 95%", t.Reason);
        Assert.Equal(93, t.Details!.Resources!.Disks![0].Percent);

        _res.Usage = Usage(88);
        await Cycle(e, 12); // próxima leitura em 60 s
        Assert.Equal(2, _res.Calls);
        Assert.Equal(DeviceStatus.Degraded, t.Status); // 88 ≥ 90 − 5: continua
        Assert.Equal("Disco C: 88%", t.Reason);

        _res.Usage = Usage(84);
        await Cycle(e, 12);
        Assert.Equal(DeviceStatus.Up, t.Status);
        Assert.Equal(84, t.Details!.Resources!.Disks![0].Percent); // leitura sempre presente (barras na tela)

        MonitorEngine.MarkSent(e.BuildSnapshot());
        _res.Usage = Usage(70);
        await Cycle(e, 12);
        Assert.Null(e.BuildChanges()); // % mudou abaixo do limite: não gera envio
    }

    [Fact]
    public async Task Snmp_failure_never_marks_down_and_drops_reading_after_three_polls()
    {
        var d = Server(new ResourceLimits(90, 90, 90));
        _res.Usage = Usage(95);
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        await Cycle(e);
        var t = e.Get(d.Id)!;
        Assert.Equal(DeviceStatus.Degraded, t.Status);

        _res.Usage = null;
        await Cycle(e, 24); // 2 leituras falharam
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        Assert.NotNull(t.Details?.Resources);
        await Cycle(e, 12); // 3ª falha: descarta
        Assert.Equal(DeviceStatus.Up, t.Status);
        Assert.Null(t.Details);
    }

    [Fact]
    public async Task Service_down_wins_over_resource_degraded()
    {
        _tcp.Outcome[1433] = TcpOutcome.Refused;
        var d = Server(new ResourceLimits(90, 90, 90), Sql);
        _res.Usage = Usage(99);
        var e = Engine();
        e.ApplyConfig(A.Config(d));
        await Cycle(e, 3);
        var t = e.Get(d.Id)!;
        Assert.Equal(DeviceStatus.Down, t.Status);
        Assert.StartsWith("Serviço SQL Server", t.Reason);
        Assert.NotNull(t.Details!.Resources);
    }

    [Fact]
    public void Rules_list_only_exceeded_items_disks_first_and_disabled_limits_are_ignored()
    {
        var u = new ResourceUsage(97, 91, [new DiskUsage("C:", 50, 100), new DiskUsage("D:", 92.7, 100)], A.T0);
        var r = ResourceRules.Evaluate(u, new ResourceLimits(90, 90, 90), new HashSet<string>());
        Assert.Equal("Disco D: 92% · CPU 97% · Memória 91%", r.Reason);
        Assert.Equal("disk:D:|cpu|mem", r.Key);

        var off = ResourceRules.Evaluate(u, new ResourceLimits(0, 0, 95), new HashSet<string>());
        Assert.Null(off.Reason);
    }

    [Theory]
    [InlineData(@"C:\ Label:Sistema  Serial Number 1a2b3c4d", "C:")]
    [InlineData(@"d:\", "D:")]
    [InlineData("/", "/")]
    [InlineData("/var/lib/mysql", "/var/lib/mysql")]
    [InlineData("/run", null)]
    [InlineData("/snap/core22/1380", null)]
    [InlineData("/dev/shm", null)]
    [InlineData("", null)]
    public void Disk_names_are_parsed(string descr, string? expected) =>
        Assert.Equal(expected, ResourceProbe.DiskName(descr));

    private static Variable St(int col, int index, ISnmpData data) => A.Row(ResourceProbe.OidStorageEntry + "." + col, index, data);

    private static IEnumerable<Variable> StorageRow(int index, string type, string descr, int units, int size, int used) =>
    [
        St(2, index, new ObjectIdentifier(type)), St(3, index, new OctetString(descr)),
        St(4, index, new Integer32(units)), St(5, index, new Integer32(size)), St(6, index, new Integer32(used)),
    ];

    [Fact]
    public void Parses_windows_storage_and_cpu()
    {
        var cpu = new[] { A.Row(ResourceProbe.OidProcessorLoad, 4, new Integer32(20)), A.Row(ResourceProbe.OidProcessorLoad, 5, new Integer32(41)) };
        var storage = StorageRow(1, ResourceProbe.TypeFixedDisk, @"C:\ Label:  Serial Number 9c", 4096, 30_000_000, 27_000_000)
            .Concat(StorageRow(2, "1.3.6.1.2.1.25.2.1.7", @"E:\", 0, 0, 0)) // CD-ROM
            .Concat(StorageRow(3, "1.3.6.1.2.1.25.2.1.3", "Virtual Memory", 65536, 1000, 900))
            .Concat(StorageRow(4, ResourceProbe.TypeRam, "Physical Memory", 65536, 262_144, 196_608))
            .ToList();
        var u = ResourceProbe.Parse(cpu, storage, A.T0);
        Assert.Equal(30.5, u.CpuPercent);
        Assert.Equal(75, u.MemoryPercent);
        var disk = Assert.Single(u.Disks!);
        Assert.Equal("C:", disk.Name);
        Assert.Equal(90, disk.Percent);
        Assert.Equal(122.9, disk.TotalGb);
    }

    [Fact]
    public void Linux_memory_discounts_buffers_and_cache_and_ignores_system_mounts()
    {
        var storage = StorageRow(1, ResourceProbe.TypeRam, "Physical memory", 1024, 8_000_000, 7_000_000)
            .Concat(StorageRow(6, "1.3.6.1.2.1.25.2.1.1", "Memory buffers", 1024, 8_000_000, 500_000))
            .Concat(StorageRow(7, "1.3.6.1.2.1.25.2.1.1", "Cached memory", 1024, 3_000_000, 2_500_000))
            .Concat(StorageRow(31, ResourceProbe.TypeFixedDisk, "/", 4096, 10_000_000, 2_500_000))
            .Concat(StorageRow(35, ResourceProbe.TypeFixedDisk, "/run", 4096, 100_000, 100))
            .Concat(StorageRow(40, ResourceProbe.TypeFixedDisk, "/snap/lxd/1", 4096, 100, 100))
            .ToList();
        var u = ResourceProbe.Parse([], storage, A.T0);
        Assert.Null(u.CpuPercent);
        Assert.Equal(50, u.MemoryPercent);
        Assert.Equal(["/"], u.Disks!.Select(x => x.Name));
        Assert.Equal(25, u.Disks![0].Percent);
    }
}

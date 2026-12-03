using Lextm.SharpSnmpLib;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NetMap.Agent;
using NetMap.Agent.Checkers;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

internal sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}

internal static class A
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    public static AgentConfig Config(params AgentDevice[] devices) =>
        new(5, 3, 2, 60, 20, 300, devices);

    public static AgentDevice Device(string name = "dev", string ip = "10.0.0.1",
        DeviceCategory cat = DeviceCategory.Other, bool gateway = false, int? tcpPort = null,
        CheckMethod method = CheckMethod.Auto, SnmpSettings? snmp = null, UplinkPort? uplink = null, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), name, ip, cat, method, tcpPort, gateway, snmp, uplink);

    public static IOptions<AgentOptions> Options() => Microsoft.Extensions.Options.Options.Create(new AgentOptions());

    public static Variable Row(string column, int index, ISnmpData data) => new(new ObjectIdentifier($"{column}.{index}"), data);
}

/// <summary>Checador falso: resultado por IP, configurável a cada ciclo.</summary>
internal sealed class FakeChecker : IReachabilityChecker
{
    public Dictionary<string, CheckResult> ByIp { get; } = new();
    public CheckResult Default { get; set; } = CheckResult.Ok(1);

    public List<CheckHint> Hints { get; } = new();

    public Task<CheckResult> CheckAsync(AgentDevice device, CheckHint hint, CancellationToken ct)
    {
        lock (Hints) Hints.Add(hint);
        return Task.FromResult(ByIp.TryGetValue(device.Ip, out var r) ? r : Default);
    }
}

internal sealed class FakePrinterProbe : IPrinterProbe
{
    public PrinterState? State { get; set; }
    public int Calls { get; private set; }
    public Task<PrinterState> ProbeAsync(AgentDevice device, CancellationToken ct)
    {
        Calls++;
        return State is null ? throw new TimeoutException("sem resposta") : Task.FromResult(State);
    }
}

internal sealed class FakePortDiagnoser : IPortDiagnoser
{
    public string Answer { get; set; } = "diag";
    public int Calls { get; private set; }
    public Task<string> DiagnoseAsync(UplinkPort uplink, CancellationToken ct) { Calls++; return Task.FromResult(Answer); }
}

/// <summary>Ping falso: <see cref="Result"/> fixo, ou uma fila de respostas (uma por ping) em <see cref="Sequence"/>.</summary>
internal sealed class FakeIcmp : IIcmpChecker
{
    public double? Result { get; set; }
    public string? Failure { get; set; }
    public Queue<PingReply> Sequence { get; } = new();
    public int Calls { get; private set; }
    public Task<PingReply> PingAsync(string host, int timeoutMs, CancellationToken ct)
    {
        Calls++;
        if (Sequence.Count > 0) return Task.FromResult(Sequence.Dequeue());
        return Task.FromResult(new PingReply(Result, Result is null ? Failure : null));
    }
}

internal sealed class FakeTcp : ITcpChecker
{
    public double? Result { get; set; }
    public TcpOutcome? Outcome { get; set; }
    public int? LastPort { get; private set; }
    public int Calls { get; private set; }
    public Task<TcpReply> ConnectAsync(string host, int port, int timeoutMs, CancellationToken ct)
    {
        LastPort = port;
        Calls++;
        var outcome = Outcome ?? (Result is null ? TcpOutcome.NoAnswer : TcpOutcome.Open);
        return Task.FromResult(new TcpReply(outcome, Result));
    }
}

/// <summary>SNMP falso: valores por OID completo; walk devolve tudo que começa com a raiz.</summary>
internal sealed class FakeSnmp : ISnmpClient
{
    public Dictionary<string, ISnmpData> Values { get; } = new();
    public bool Unreachable { get; set; }
    public HashSet<string> FailingWalks { get; } = new();
    public int Walks { get; private set; }

    public Task<ISnmpData?> GetAsync(SnmpTarget target, string oid, CancellationToken ct)
    {
        if (Unreachable) throw new TimeoutException();
        return Task.FromResult(Values.TryGetValue(oid, out var v) ? v : null);
    }

    public Task<IReadOnlyList<Variable>> WalkAsync(SnmpTarget target, string rootOid, CancellationToken ct)
    {
        Walks++;
        if (Unreachable || FailingWalks.Contains(rootOid)) throw new TimeoutException();
        IReadOnlyList<Variable> rows = Values.Where(kv => kv.Key.StartsWith(rootOid + ".", StringComparison.Ordinal))
            .Select(kv => new Variable(new ObjectIdentifier(kv.Key), kv.Value)).ToList();
        return Task.FromResult(rows);
    }
}

/// <summary>Leitura falsa de recursos: <see cref="Usage"/> null = SNMP sem resposta.</summary>
internal sealed class FakeResourceProbe : IResourceProbe
{
    public ResourceUsage? Usage { get; set; }
    public int Calls { get; private set; }
    public Task<ResourceUsage> ReadAsync(AgentDevice device, CancellationToken ct)
    {
        Calls++;
        return Usage is null ? throw new TimeoutException("SNMP sem resposta") : Task.FromResult(Usage);
    }
}

/// <summary>Sensor falso: <see cref="Reading"/> null = SNMP sem resposta.</summary>
internal sealed class FakeSensorProbe : ISensorProbe
{
    public SensorReading? Reading { get; set; }
    public int Calls { get; private set; }
    public Task<SensorReading> ReadAsync(AgentDevice device, CancellationToken ct)
    {
        Calls++;
        return Reading is null ? throw new TimeoutException("SNMP sem resposta") : Task.FromResult(Reading);
    }
}

internal static class EngineFactory
{
    public static MonitorEngine Create(FakeChecker checker, ManualTime time,
        FakePrinterProbe? printer = null, FakePortDiagnoser? port = null,
        ITcpChecker? tcp = null, IResourceProbe? resources = null, ISensorProbe? sensor = null) =>
        new(checker, printer ?? new FakePrinterProbe(), port ?? new FakePortDiagnoser(),
            tcp ?? new FakeTcp(), resources ?? new FakeResourceProbe(), sensor ?? new FakeSensorProbe(), A.Options(), time,
            NullLogger<MonitorEngine>.Instance);
}

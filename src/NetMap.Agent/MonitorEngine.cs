using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using NetMap.Agent.Checkers;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Agent;

/// <summary>Relatório pronto para envio e as chaves a confirmar quando o servidor aceitar.</summary>
public sealed record PendingReport(AgentReport Report, IReadOnlyList<(DeviceTracker Tracker, string Key)> Keys);

/// <summary>
/// Núcleo do agente, sem temporização: aplica a configuração, roda um ciclo de checagens,
/// dispara as consultas SNMP e monta os relatórios. O <see cref="MonitorWorker"/> cuida do "quando".
/// </summary>
public sealed class MonitorEngine
{
    private const int MaxParallelSnmp = 16;

    private readonly IReachabilityChecker _checker;
    private readonly IPrinterProbe _printerProbe;
    private readonly IPortDiagnoser _portDiagnoser;
    private readonly AgentOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<MonitorEngine> _log;
    private readonly LogThrottle _throttle;
    private readonly ConcurrentDictionary<Guid, DeviceTracker> _trackers = new();
    private readonly SemaphoreSlim _snmpGate = new(MaxParallelSnmp);
    private readonly ConcurrentDictionary<Task, byte> _background = new();
    private readonly object _configGate = new();
    private volatile AgentConfig? _config;

    public MonitorEngine(IReachabilityChecker checker, IPrinterProbe printerProbe, IPortDiagnoser portDiagnoser,
        IOptions<AgentOptions> options, TimeProvider time, ILogger<MonitorEngine> log)
    {
        _checker = checker;
        _printerProbe = printerProbe;
        _portDiagnoser = portDiagnoser;
        _options = options.Value;
        _time = time;
        _log = log;
        _throttle = new LogThrottle(time, TimeSpan.FromMinutes(5));
    }

    public AgentConfig? Config => _config;
    public IReadOnlyCollection<DeviceTracker> Trackers => _trackers.Values.ToList();
    public DeviceTracker? Get(Guid id) => _trackers.GetValueOrDefault(id);

    /// <summary>Aplica uma configuração nova: adiciona/remove equipamentos, mantendo o estado dos existentes.</summary>
    public void ApplyConfig(AgentConfig config)
    {
        config = Sanitize(config);
        var now = _time.GetUtcNow();
        lock (_configGate)
        {
            var ids = new HashSet<Guid>();
            foreach (var d in config.Devices)
            {
                if (!ids.Add(d.Id)) continue;
                if (_trackers.TryGetValue(d.Id, out var t) && t.TryUpdate(d, config, now)) continue;
                _trackers[d.Id] = new DeviceTracker(d, config, now);
                if (t is not null) _log.LogInformation("Equipamento {Name} mudou de IP/método; estado reiniciado", d.Name);
            }
            foreach (var id in _trackers.Keys.Where(id => !ids.Contains(id)).ToList())
                _trackers.TryRemove(id, out _);

            var first = _config is null;
            _config = config;
            if (first) _log.LogInformation("Configuração recebida: {Count} equipamento(s)", _trackers.Count);
        }
    }

    /// <summary>Checa todos os equipamentos em paralelo (limitado) e agenda SNMP.</summary>
    public async Task RunCycleAsync(CancellationToken ct)
    {
        var config = _config;
        if (config is null) return;
        var trackers = _trackers.Values.ToList();

        await Parallel.ForEachAsync(trackers,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _options.MaxParallelChecks), CancellationToken = ct },
            async (t, token) =>
            {
                CheckResult r;
                try { r = await _checker.CheckAsync(t.Device, token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex) { r = CheckResult.Fail("Erro na checagem: " + ex.Message); }

                var before = t.Status;
                t.Record(r, _time.GetUtcNow());
                if (t.Status != before && before != DeviceStatus.Unknown)
                    _log.LogInformation("{Name} ({Ip}): {Old} → {New} {Reason}", t.Device.Name, t.Device.Ip, before, t.Status, t.Reason);
            });

        ScheduleSnmp(trackers, config, ct);
    }

    private void ScheduleSnmp(List<DeviceTracker> trackers, AgentConfig config, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var printerEvery = TimeSpan.FromSeconds(config.PrinterSnmpIntervalSeconds);
        var portEvery = TimeSpan.FromSeconds(Math.Max(5, _options.PortDiagnosisIntervalSeconds));

        foreach (var t in trackers)
        {
            var d = t.Device;
            if (d.Category == DeviceCategory.Printer && d.Snmp is not null && t.IsReachable
                && (t.LastPrinterPoll is null || now - t.LastPrinterPoll >= printerEvery)
                && t.TryBeginPrinterPoll())
            {
                t.LastPrinterPoll = now;
                Track(PollPrinterAsync(t, ct));
            }

            if (d.Uplink is not null && t.IsDown
                && (t.LastPortDiagnosis is null || now - t.LastPortDiagnosis >= portEvery)
                && t.TryBeginPortDiagnosis())
            {
                t.LastPortDiagnosis = now;
                Track(DiagnosePortAsync(t, d.Uplink, ct));
            }
        }
    }

    private async Task PollPrinterAsync(DeviceTracker t, CancellationToken ct)
    {
        try
        {
            await _snmpGate.WaitAsync(ct);
            try
            {
                var state = await _printerProbe.ProbeAsync(t.Device, ct);
                t.SetPrinterState(state, _time.GetUtcNow());
            }
            finally { _snmpGate.Release(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // Falha de SNMP não derruba o equipamento: só ping/TCP decidem se está no ar.
            if (_throttle.ShouldLog("printer:" + t.Device.Id))
                _log.LogWarning("SNMP da impressora {Name} ({Ip}) falhou: {Error}", t.Device.Name, t.Device.Ip, ex.Message);
        }
        finally { t.EndPrinterPoll(); }
    }

    private async Task DiagnosePortAsync(DeviceTracker t, UplinkPort uplink, CancellationToken ct)
    {
        try
        {
            await _snmpGate.WaitAsync(ct);
            try
            {
                var text = await _portDiagnoser.DiagnoseAsync(uplink, ct);
                t.SetPortDiagnosis(text, _time.GetUtcNow());
            }
            finally { _snmpGate.Release(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _log.LogWarning("Diagnóstico de porta de {Name} falhou: {Error}", t.Device.Name, ex.Message);
        }
        finally { t.EndPortDiagnosis(); }
    }

    private void Track(Task task)
    {
        _background[task] = 0;
        task.ContinueWith(x => _background.TryRemove(x, out _), TaskScheduler.Default);
    }

    /// <summary>Aguarda as consultas SNMP em andamento (usado nos testes e no desligamento).</summary>
    public Task WaitForBackgroundAsync() => Task.WhenAll(_background.Keys.ToList());

    /// <summary>Só os equipamentos com mudança pendente. Null se não há nada a enviar.</summary>
    public PendingReport? BuildChanges()
    {
        var items = _trackers.Values.Where(t => t.HasPendingChange)
            .Select(t => (t, r: t.CreateReading())).Where(x => x.r is not null).ToList();
        if (items.Count == 0) return null;
        return Build(false, items!);
    }

    /// <summary>Snapshot completo (heartbeat): todos os equipamentos com estado conhecido, mesmo que zero.</summary>
    public PendingReport BuildSnapshot()
    {
        var items = _trackers.Values.Select(t => (t, r: t.CreateReading())).Where(x => x.r is not null).ToList();
        return Build(true, items!);
    }

    private static PendingReport Build(bool full, List<(DeviceTracker t, (DeviceReading Reading, string Key)? r)> items)
    {
        var readings = items.Select(x => x.r!.Value.Reading).ToList();
        var keys = items.Select(x => (x.t, x.r!.Value.Key)).ToList();
        return new PendingReport(new AgentReport(AgentVersion.Current, full, readings), keys);
    }

    /// <summary>O servidor aceitou o relatório: as mudanças enviadas deixam de estar pendentes.</summary>
    public static void MarkSent(PendingReport sent)
    {
        foreach (var (t, key) in sent.Keys) t.MarkReported(key);
    }

    private static AgentConfig Sanitize(AgentConfig c) => c with
    {
        CheckIntervalSeconds = Math.Max(1, c.CheckIntervalSeconds),
        FailuresToDown = Math.Max(1, c.FailuresToDown),
        SuccessesToUp = Math.Max(1, c.SuccessesToUp),
        PrinterSnmpIntervalSeconds = Math.Max(10, c.PrinterSnmpIntervalSeconds),
        Devices = c.Devices ?? [],
    };
}

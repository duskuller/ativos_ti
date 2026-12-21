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
    private const int MaxParallelServiceChecks = 64;

    /// <summary>Intervalo da leitura de CPU/memória/disco por SNMP.</summary>
    public static readonly TimeSpan ResourceInterval = TimeSpan.FromSeconds(60);

    /// <summary>Intervalo da leitura do nobreak/sensor de temperatura por SNMP.</summary>
    public static readonly TimeSpan SensorInterval = TimeSpan.FromSeconds(30);

    private readonly IReachabilityChecker _checker;
    private readonly IPrinterProbe _printerProbe;
    private readonly IPortDiagnoser _portDiagnoser;
    private readonly ITcpChecker _tcp;
    private readonly IResourceProbe _resourceProbe;
    private readonly ISensorProbe _sensorProbe;
    private readonly ISystemInfoProbe? _systemProbe;
    private readonly ITrafficProbe? _trafficProbe;
    private readonly IInterfaceLister? _interfaceLister;
    private readonly ConcurrentDictionary<Guid, DeviceInterfaces> _pendingInterfaces = new();

    /// <summary>De quanto em quanto tempo reenviar a lista de portas dos equipamentos marcados.</summary>
    public static readonly TimeSpan InterfaceListInterval = TimeSpan.FromHours(1);
    private readonly SemaphoreSlim _serviceGate = new(MaxParallelServiceChecks);
    private readonly AgentOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<MonitorEngine> _log;
    private readonly LogThrottle _throttle;
    private readonly ConcurrentDictionary<Guid, DeviceTracker> _trackers = new();
    private readonly SemaphoreSlim _snmpGate = new(MaxParallelSnmp);
    private readonly ConcurrentDictionary<Task, byte> _background = new();
    private readonly object _configGate = new();
    private volatile AgentConfig? _config;
    private SemaphoreSlim? _checkGate;
    private int _checkGateSize;
    private int _inFlight;

    public MonitorEngine(IReachabilityChecker checker, IPrinterProbe printerProbe, IPortDiagnoser portDiagnoser,
        ITcpChecker tcp, IResourceProbe resourceProbe, ISensorProbe sensorProbe,
        IOptions<AgentOptions> options, TimeProvider time, ILogger<MonitorEngine> log, ISystemInfoProbe? systemProbe = null,
        ITrafficProbe? trafficProbe = null, IInterfaceLister? interfaceLister = null)
    {
        _trafficProbe = trafficProbe;
        _interfaceLister = interfaceLister;
        _systemProbe = systemProbe;
        _sensorProbe = sensorProbe;
        _tcp = tcp;
        _resourceProbe = resourceProbe;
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

    /// <summary>Testes ainda em andamento quando o último ciclo terminou (equipamentos lentos/fora do ar).</summary>
    public int ChecksStillRunning => Volatile.Read(ref _inFlight);

    /// <summary>
    /// Checa todos os equipamentos em paralelo (limitado por <see cref="AgentOptions.MaxParallelChecks"/>) e agenda SNMP.
    /// <para>
    /// Espera no máximo ~90 % do intervalo: um equipamento fora do ar (que leva segundos para dar timeout)
    /// não atrasa o ciclo de todos os outros — o teste dele continua em segundo plano e é registrado quando
    /// terminar; enquanto isso, o ciclo seguinte pula só esse equipamento.
    /// </para>
    /// <para>
    /// Com muitos equipamentos (mais que o paralelismo), os inícios são espalhados pela primeira metade do
    /// intervalo, em vez de uma rajada de centenas de pings no mesmo instante — rajadas assim disparam
    /// proteções anti-DoS/IPS de firewalls (ex.: "icmp_sweep" do FortiGate) e limitadores de ICMP.
    /// </para>
    /// </summary>
    public async Task RunCycleAsync(CancellationToken ct)
    {
        var config = _config;
        if (config is null) return;
        var trackers = _trackers.Values.ToList();
        var interval = TimeSpan.FromSeconds(config.CheckIntervalSeconds);
        var parallel = Math.Max(1, _options.MaxParallelChecks);
        if (_checkGate is null || _checkGateSize != parallel)
        {
            _checkGate = new SemaphoreSlim(parallel);
            _checkGateSize = parallel;
        }
        var gate = _checkGate;

        var spread = trackers.Count > parallel ? interval * 0.5 : TimeSpan.Zero;
        var tasks = new List<Task>(trackers.Count);
        for (var i = 0; i < trackers.Count; i++)
        {
            var t = trackers[i];
            if (!t.TryBeginCheck()) continue; // teste anterior ainda em andamento
            var offset = spread == TimeSpan.Zero ? TimeSpan.Zero : spread * i / trackers.Count;
            Interlocked.Increment(ref _inFlight);
            tasks.Add(CheckOneAsync(t, gate, offset, ct));
        }

        var all = Task.WhenAll(tasks);
        try
        {
            await all.WaitAsync(interval * 0.9, ct);
        }
        catch (TimeoutException)
        {
            // Os lentos seguem em segundo plano (Track) e registram o resultado quando terminarem.
            Track(all);
        }

        ScheduleSnmp(trackers, config, ct);
    }

    private async Task CheckOneAsync(DeviceTracker t, SemaphoreSlim gate, TimeSpan offset, CancellationToken ct)
    {
        try
        {
            if (offset > TimeSpan.Zero) await Task.Delay(offset, _time, ct);
            await gate.WaitAsync(ct);
            CheckResult r;
            try { r = await _checker.CheckAsync(t.Device, t.Hint, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { r = CheckResult.Fail("Erro na checagem: " + ex.Message); }
            finally { gate.Release(); }

            var before = t.Status;
            t.Record(r, _time.GetUtcNow());
            if (t.IsReachable && t.Device.Services is { Count: > 0 } services)
                t.RecordServices(await CheckServicesAsync(t.Device, services, ct), _time.GetUtcNow());
            if (t.Status != before && before != DeviceStatus.Unknown)
                _log.LogInformation("{Name} ({Ip}): {Old} → {New} {Reason}", t.Device.Name, t.Device.Ip, before, t.Status, t.Reason);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            t.EndCheck();
            Interlocked.Decrement(ref _inFlight);
        }
    }

    /// <summary>
    /// Conecta em cada porta de serviço (em paralelo, com limite próprio). Aqui "recusada" = serviço parado,
    /// independentemente de <see cref="AgentOptions.TcpRefusedMeansUp"/> (o servidor está no ar; o que importa é o serviço).
    /// </summary>
    private async Task<IReadOnlyList<(ServiceCheck, bool, double?)>> CheckServicesAsync(
        AgentDevice device, IReadOnlyList<ServiceCheck> services, CancellationToken ct)
    {
        var timeout = Math.Max(100, _options.TcpTimeoutMs);
        var tasks = services.Where(s => s is not null && s.Port is > 0 and <= 65535).Select(async s =>
        {
            await _serviceGate.WaitAsync(ct);
            try
            {
                var reply = await _tcp.ConnectAsync(device.Ip, s.Port, timeout, ct);
                return (s, reply.Outcome == TcpOutcome.Open, reply.Ms);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { return (s, false, (double?)null); }
            finally { _serviceGate.Release(); }
        });
        return await Task.WhenAll(tasks);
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

            if (d.Resources is not null && d.Snmp is not null && t.IsReachable
                && (t.LastResourcePoll is null || now - t.LastResourcePoll >= ResourceInterval)
                && t.TryBeginResourcePoll())
            {
                t.LastResourcePoll = now;
                Track(PollResourcesAsync(t, ct));
            }

            if (d.Sensor is { } sensor && d.Snmp is not null && t.IsReachable
                && (sensor.Kind == SensorKind.Ups || !string.IsNullOrWhiteSpace(sensor.Oid))
                && (t.LastSensorPoll is null || now - t.LastSensorPoll >= SensorInterval)
                && t.TryBeginSensorPoll())
            {
                t.LastSensorPoll = now;
                Track(PollSensorAsync(t, ct));
            }

            if (_systemProbe is not null && config.SystemInfoIntervalSeconds is int sysEvery && sysEvery > 0
                && d.Snmp is not null && t.IsReachable
                && (t.LastSystemPoll is null || now - t.LastSystemPoll >= TimeSpan.FromSeconds(Math.Max(300, sysEvery)))
                && t.TryBeginSystemPoll())
            {
                t.LastSystemPoll = now;
                Track(PollSystemAsync(t, ct));
            }

            if (_trafficProbe is not null && d.Traffic is not null
                && (t.LastTrafficPoll is null || now - t.LastTrafficPoll >= TrafficRules.PollInterval)
                && t.TryBeginTrafficPoll())
            {
                t.LastTrafficPoll = now;
                Track(PollTrafficAsync(t, d.Traffic, ct));
            }

            if (_interfaceLister is not null && d.ListInterfaces && d.Snmp is not null && t.IsReachable
                && (t.LastInterfacePoll is null || now - t.LastInterfacePoll >= InterfaceListInterval)
                && t.TryBeginInterfacePoll())
            {
                t.LastInterfacePoll = now;
                Track(ListInterfacesAsync(t, ct));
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

    private async Task PollResourcesAsync(DeviceTracker t, CancellationToken ct)
    {
        try
        {
            await _snmpGate.WaitAsync(ct);
            try
            {
                var usage = await _resourceProbe.ReadAsync(t.Device, ct);
                t.SetResources(usage, _time.GetUtcNow());
            }
            finally { _snmpGate.Release(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // Falha de SNMP nunca derruba: só mantém a última leitura por mais algumas tentativas.
            t.ResourcePollFailed(_time.GetUtcNow());
            if (_throttle.ShouldLog("resources:" + t.Device.Id))
                _log.LogWarning("Leitura de CPU/memória/disco de {Name} ({Ip}) por SNMP falhou: {Error}", t.Device.Name, t.Device.Ip, ex.Message);
        }
        finally { t.EndResourcePoll(); }
    }

    private async Task PollSensorAsync(DeviceTracker t, CancellationToken ct)
    {
        try
        {
            await _snmpGate.WaitAsync(ct);
            try
            {
                var reading = await _sensorProbe.ReadAsync(t.Device, ct);
                t.SetSensor(reading, _time.GetUtcNow());
            }
            finally { _snmpGate.Release(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // Falha de SNMP nunca derruba: só mantém a última leitura por mais uma tentativa.
            t.SensorPollFailed(_time.GetUtcNow());
            if (_throttle.ShouldLog("sensor:" + t.Device.Id))
                _log.LogWarning("Leitura do sensor de {Name} ({Ip}) por SNMP falhou: {Error}", t.Device.Name, t.Device.Ip, ex.Message);
        }
        finally { t.EndSensorPoll(); }
    }

    private async Task PollSystemAsync(DeviceTracker t, CancellationToken ct)
    {
        try
        {
            await _snmpGate.WaitAsync(ct);
            try
            {
                var reading = await _systemProbe!.ReadAsync(t.Device, ct);
                t.SetSystemInfo(reading, _time.GetUtcNow());
            }
            finally { _snmpGate.Release(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // Sem SNMP (comunidade errada, desligado no equipamento): só não tem firmware/reinicialização.
            if (_throttle.ShouldLog("system:" + t.Device.Id))
                _log.LogInformation("Leitura de firmware/tempo ligado de {Name} ({Ip}) por SNMP falhou: {Error}", t.Device.Name, t.Device.Ip, ex.Message);
        }
        finally { t.EndSystemPoll(); }
    }

    private async Task PollTrafficAsync(DeviceTracker t, TrafficSource source, CancellationToken ct)
    {
        try
        {
            await _snmpGate.WaitAsync(ct);
            try
            {
                var counters = await _trafficProbe!.ReadAsync(source, ct);
                t.SetTraffic(counters, _time.GetUtcNow());
            }
            finally { _snmpGate.Release(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            t.TrafficPollFailed(_time.GetUtcNow());
            if (_throttle.ShouldLog("traffic:" + t.Device.Id))
                _log.LogWarning("Leitura do tráfego do link {Name} (porta {Port} em {Host}) por SNMP falhou: {Error}",
                    t.Device.Name, source.Interface, source.Host, ex.Message);
        }
        finally { t.EndTrafficPoll(); }
    }

    private async Task ListInterfacesAsync(DeviceTracker t, CancellationToken ct)
    {
        try
        {
            await _snmpGate.WaitAsync(ct);
            try
            {
                var list = await _interfaceLister!.ListAsync(t.Device, ct);
                if (list.Count > 0) _pendingInterfaces[t.Device.Id] = new DeviceInterfaces(t.Device.Id, list);
            }
            finally { _snmpGate.Release(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_throttle.ShouldLog("interfaces:" + t.Device.Id))
                _log.LogInformation("Leitura da lista de portas de {Name} ({Ip}) por SNMP falhou: {Error}", t.Device.Name, t.Device.Ip, ex.Message);
        }
        finally { t.EndInterfacePoll(); }
    }

    /// <summary>Listas de portas lidas e ainda não enviadas (esvazia a fila). Null se não há nada.</summary>
    public InterfaceReport? TakeInterfaces()
    {
        if (_pendingInterfaces.IsEmpty) return null;
        var list = new List<DeviceInterfaces>();
        foreach (var id in _pendingInterfaces.Keys.ToList())
            if (_pendingInterfaces.TryRemove(id, out var x)) list.Add(x);
        return list.Count == 0 ? null : new InterfaceReport(list);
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

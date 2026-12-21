using System.Globalization;
using NetMap.Agent.Checkers;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Agent;

/// <summary>
/// Estado de um equipamento no agente: histerese, janela de qualidade, desde quando está no
/// estado atual, dados SNMP e o que já foi enviado ao servidor. Seguro para várias threads.
/// </summary>
public sealed class DeviceTracker
{
    public const int QualityWindowSize = 20;
    public const int MinSamplesForDegraded = 10;

    /// <summary>Para sair do amarelo a perda precisa cair abaixo de (limite × este fator) — evita pisca-pisca.</summary>
    public const double LossRecoverFactor = 0.5;
    /// <summary>Para sair do amarelo a latência mediana precisa cair abaixo de (limite × este fator).</summary>
    public const double LatencyRecoverFactor = 0.8;

    private readonly object _gate = new();
    private readonly LinkQuality _quality = new(QualityWindowSize);
    private Hysteresis _hysteresis;
    private AgentConfig _config;
    private string? _lastFailureReason;
    private PrinterState? _printer;
    private string? _portDiagnosis;
    private string _changeKey = "";
    private string? _reportedKey;
    private int _snmpBusy;
    private int _portBusy;
    private int _checkBusy;
    private bool _qualityBad;
    private string? _warning;
    private bool _preferTcp;
    private readonly Dictionary<(string Name, int Port), ServiceState> _services = [];
    private ResourceUsage? _resources;
    private int _resourceFailures;
    private int _resourceBusy;
    private ResourceEvaluation _resourceEval = ResourceEvaluation.None;

    private SensorState _sensor = new();
    private int _sensorFailures;
    private int _sensorBusy;

    private DeviceSystemInfo? _system;
    private int _systemBusy;

    // Tráfego do link: leitura anterior dos contadores e a última taxa calculada.
    private TrafficCounters? _trafficPrev;
    private DateTimeOffset _trafficPrevAt;
    private LinkTraffic? _traffic;
    private int _trafficFailures;
    private int _trafficBusy;
    private int _interfaceBusy;

    /// <summary>Leituras de tráfego seguidas sem resposta até descartar a última taxa.</summary>
    public const int TrafficFailuresToDrop = 3;

    /// <summary>Diferença máxima entre duas leituras do horário de ligar para considerar o mesmo boot (relógio/atraso do SNMP).</summary>
    public static readonly TimeSpan BootJitter = TimeSpan.FromMinutes(5);

    /// <summary>Leituras de sensor (nobreak/temperatura) seguidas sem resposta até descartar a última leitura boa.</summary>
    public const int SensorFailuresToDrop = 2;

    /// <summary>Leituras de recursos seguidas sem resposta até descartar a última leitura boa.</summary>
    public const int ResourceFailuresToDrop = 3;

    private sealed class ServiceState(ServiceCheck check, AgentConfig config)
    {
        public ServiceCheck Check { get; } = check;
        public Hysteresis Hysteresis { get; } = new(config.FailuresToDown, config.SuccessesToUp);
        public double? LatencyMs { get; set; }
    }

    public DeviceTracker(AgentDevice device, AgentConfig config, DateTimeOffset now)
    {
        Device = device;
        _config = config;
        _hysteresis = new Hysteresis(config.FailuresToDown, config.SuccessesToUp);
        SyncServices(device.Services, config, false);
        Since = now;
        Recompute(now);
    }

    public AgentDevice Device { get; private set; }
    public DeviceStatus Status { get; private set; } = DeviceStatus.Unknown;
    public string? Reason { get; private set; }
    public DateTimeOffset Since { get; private set; }
    public DeviceDetails? Details { get; private set; }

    /// <summary>Respondeu (pela histerese) — só então vale consultar SNMP da impressora.</summary>
    public bool IsReachable { get { lock (_gate) return _hysteresis.IsUp == true; } }
    public bool IsDown { get { lock (_gate) return _hysteresis.IsUp == false; } }

    /// <summary>Dica para o próximo teste: já está fora (1 tentativa basta) / no Auto, a porta TCP respondeu da última vez.</summary>
    public Checkers.CheckHint Hint { get { lock (_gate) return new(_hysteresis.IsUp == false, _preferTcp); } }

    /// <summary>Marca o teste de alcance como em andamento (um teste lento não se sobrepõe ao próximo ciclo).</summary>
    public bool TryBeginCheck() => Interlocked.CompareExchange(ref _checkBusy, 1, 0) == 0;
    public void EndCheck() => Volatile.Write(ref _checkBusy, 0);

    // Agendamento das consultas SNMP (controlado pelo MonitorEngine).
    public DateTimeOffset? LastPrinterPoll { get; set; }
    public DateTimeOffset? LastPortDiagnosis { get; set; }
    public DateTimeOffset? LastResourcePoll { get; set; }

    public DateTimeOffset? LastSensorPoll { get; set; }
    public DateTimeOffset? LastSystemPoll { get; set; }
    public bool TryBeginSystemPoll() => Interlocked.CompareExchange(ref _systemBusy, 1, 0) == 0;
    public void EndSystemPoll() => Volatile.Write(ref _systemBusy, 0);
    public bool TryBeginSensorPoll() => Interlocked.CompareExchange(ref _sensorBusy, 1, 0) == 0;
    public void EndSensorPoll() => Volatile.Write(ref _sensorBusy, 0);

    public DateTimeOffset? LastTrafficPoll { get; set; }
    public bool TryBeginTrafficPoll() => Interlocked.CompareExchange(ref _trafficBusy, 1, 0) == 0;
    public void EndTrafficPoll() => Volatile.Write(ref _trafficBusy, 0);
    public DateTimeOffset? LastInterfacePoll { get; set; }
    public bool TryBeginInterfacePoll() => Interlocked.CompareExchange(ref _interfaceBusy, 1, 0) == 0;
    public void EndInterfacePoll() => Volatile.Write(ref _interfaceBusy, 0);

    public bool TryBeginResourcePoll() => Interlocked.CompareExchange(ref _resourceBusy, 1, 0) == 0;
    public void EndResourcePoll() => Volatile.Write(ref _resourceBusy, 0);

    /// <summary>Marca a consulta SNMP da impressora como em andamento. False se já estava.</summary>
    public bool TryBeginPrinterPoll() => Interlocked.CompareExchange(ref _snmpBusy, 1, 0) == 0;
    public void EndPrinterPoll() => Volatile.Write(ref _snmpBusy, 0);
    public bool TryBeginPortDiagnosis() => Interlocked.CompareExchange(ref _portBusy, 1, 0) == 0;
    public void EndPortDiagnosis() => Volatile.Write(ref _portBusy, 0);

    /// <summary>Há mudança de estado/motivo/detalhes ainda não confirmada pelo servidor.</summary>
    public bool HasPendingChange
    {
        get { lock (_gate) return Status != DeviceStatus.Unknown && _changeKey != _reportedKey; }
    }

    /// <summary>
    /// Atualiza cadastro e limites sem perder o estado atual. Retorna false se mudou o IP ou o método
    /// de checagem — nesse caso o chamador deve criar um tracker novo.
    /// </summary>
    public bool TryUpdate(AgentDevice device, AgentConfig config, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (device.Ip != Device.Ip || device.Method != Device.Method || device.TcpPort != Device.TcpPort)
                return false;

            var limitsChanged = config.FailuresToDown != _config.FailuresToDown || config.SuccessesToUp != _config.SuccessesToUp;
            if (limitsChanged) _hysteresis = Seed(config, _hysteresis.IsUp);
            SyncServices(device.Services, config, limitsChanged);
            if (device.Resources is null || device.Snmp is null || device.Snmp != Device.Snmp)
                ClearResources();
            if (device.Sensor != Device.Sensor || device.Snmp != Device.Snmp)
                ClearSensor();
            if (device.Snmp is null || device.Snmp != Device.Snmp) { _system = null; LastSystemPoll = null; }

            if (device.Uplink != Device.Uplink) { _portDiagnosis = null; LastPortDiagnosis = null; }
            if (device.Traffic != Device.Traffic) ClearTraffic();
            if (device.ListInterfaces && (!Device.ListInterfaces || device.Snmp != Device.Snmp)) LastInterfacePoll = null;
            if (device.Snmp != Device.Snmp || device.Category != Device.Category) { _printer = null; LastPrinterPoll = null; }

            Device = device;
            _config = config;
            _resourceEval = ResourceRules.Evaluate(_resources, device.Resources, _resourceEval.Bad);
            Recompute(now);
            return true;
        }
    }

    /// <summary>Registra o resultado de uma checagem. Retorna true se o equipamento acabou de cair.</summary>
    public bool Record(CheckResult r, DateTimeOffset now)
    {
        lock (_gate)
        {
            for (var i = 0; i < r.LostProbes; i++) _quality.AddLoss();
            if (r.Success) _quality.AddSuccess(r.LatencyMs);
            else _quality.AddLoss();
            // Motivo congelado enquanto está fora: roteadores limitam mensagens ICMP de erro (ex.: Cisco
            // "ip icmp rate-limit unreachable"), então o motivo alternaria entre "inalcançável" e "sem resposta"
            // a cada ciclo, gerando envios e mudanças de texto sem nada ter mudado de verdade.
            if (!r.Success && _hysteresis.IsUp != false) _lastFailureReason = r.FailureReason;
            _warning = r.Success ? r.Warning : null;
            if (r.Success) _preferTcp = r.ViaTcp;

            var changed = _hysteresis.Record(r.Success);
            if (changed && _hysteresis.IsUp == false)
            {
                // Caiu: dados da impressora ficaram velhos; diagnóstico de porta deve rodar já.
                _printer = null;
                LastPrinterPoll = null;
                LastPortDiagnosis = null;
                ClearResources();
                ClearSensor();
                SyncServices(Device.Services, _config, reset: true); // serviços recomeçam do zero quando voltar
            }
            else if (changed && _hysteresis.IsUp == true)
            {
                _portDiagnosis = null;
                LastPortDiagnosis = null;
                LastPrinterPoll = null; // voltou: lê a impressora na próxima oportunidade
                LastResourcePoll = null;
                LastSensorPoll = null;
                LastSystemPoll = null; // voltou: lê de novo (pode ter reiniciado)
            }
            Recompute(now);
            return changed && _hysteresis.IsUp == false;
        }
    }

    /// <summary>
    /// Resultado dos testes de serviço (porta TCP) deste ciclo; null = sucesso (conectou) com a latência.
    /// Cada serviço tem histerese própria (mesmos limites do equipamento). Ignorado se o equipamento não está no ar.
    /// </summary>
    public void RecordServices(IReadOnlyList<(ServiceCheck Check, bool Up, double? LatencyMs)> results, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_hysteresis.IsUp != true) return;
            foreach (var (check, up, ms) in results)
            {
                if (!_services.TryGetValue((check.Name, check.Port), out var st)) continue; // saiu da configuração
                st.Hysteresis.Record(up);
                st.LatencyMs = up ? ms : null;
            }
            Recompute(now);
        }
    }

    /// <summary>Nova leitura de CPU/memória/disco.</summary>
    public void SetResources(ResourceUsage usage, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_hysteresis.IsUp != true || Device.Resources is null) return;
            _resources = usage;
            _resourceFailures = 0;
            _resourceEval = ResourceRules.Evaluate(usage, Device.Resources, _resourceEval.Bad);
            Recompute(now);
        }
    }

    /// <summary>Leitura de recursos falhou: mantém a última boa por até <see cref="ResourceFailuresToDrop"/> leituras. Nunca derruba.</summary>
    public void ResourcePollFailed(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_resources is null || ++_resourceFailures < ResourceFailuresToDrop) return;
            ClearResources();
            Recompute(now);
        }
    }

    /// <summary>
    /// Nova leitura de sistema (descrição, modelo, firmware, tempo ligado). O horário de ligar = agora − tempo ligado;
    /// se ficar a menos de <see cref="BootJitter"/> do anterior, mantém o anterior (não gera envio à toa).
    /// Falha de leitura não apaga a última boa: firmware e reinicialização mudam raramente.
    /// </summary>
    public void SetSystemInfo(SystemReading r, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_hysteresis.IsUp != true || Device.Snmp is null) return;
            DateTimeOffset? boot = r.UptimeSeconds is { } up ? now - TimeSpan.FromSeconds(up) : null;
            if (boot is { } b && _system?.BootAt is { } old && (b - old).Duration() < BootJitter) boot = old;
            boot = boot is { } bb ? new DateTimeOffset(bb.Ticks - bb.Ticks % TimeSpan.TicksPerSecond, bb.Offset) : null;
            var info = new DeviceSystemInfo(r.Description, r.Model, r.Firmware, boot);
            if (info.Description is null && info.Model is null && info.Firmware is null && info.BootAt is null) return;
            _system = info;
            Recompute(now);
        }
    }

    /// <summary>
    /// Nova leitura dos contadores da porta do link. A taxa sai da diferença para a leitura anterior; na primeira
    /// leitura (ou se a porta mudou de ifIndex / o contador voltou atrás) só guarda os contadores.
    /// </summary>
    public void SetTraffic(TrafficCounters c, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (Device.Traffic is null) return;
            _trafficFailures = 0;
            var prev = _trafficPrev;
            var seconds = (now - _trafficPrevAt).TotalSeconds;
            _trafficPrev = c;
            _trafficPrevAt = now;
            if (prev is null || prev.Index != c.Index || prev.Counter64 != c.Counter64) return;
            var inMbps = TrafficRules.RateMbps(prev.InOctets, c.InOctets, seconds, c.Counter64);
            var outMbps = TrafficRules.RateMbps(prev.OutOctets, c.OutOctets, seconds, c.Counter64);
            if (inMbps is null || outMbps is null) return;
            _traffic = new LinkTraffic(Math.Round(inMbps.Value, 2), Math.Round(outMbps.Value, 2), c.SpeedMbps,
                c.Name ?? Device.Traffic.Interface, now);
            Recompute(now);
        }
    }

    /// <summary>Leitura de tráfego falhou: mantém a última taxa por até <see cref="TrafficFailuresToDrop"/> leituras. Nunca derruba.</summary>
    public void TrafficPollFailed(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (++_trafficFailures < TrafficFailuresToDrop) return;
            var had = _traffic is not null;
            ClearTraffic();
            if (had) Recompute(now);
        }
    }

    private void ClearTraffic()
    {
        _traffic = null;
        _trafficPrev = null;
        _trafficFailures = 0;
        LastTrafficPoll = null;
    }

    /// <summary>Nova leitura do nobreak/sensor de temperatura.</summary>
    public void SetSensor(SensorReading reading, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_hysteresis.IsUp != true || Device.Sensor is null) return;
            _sensorFailures = 0;
            _sensor.Apply(reading, Device.Sensor);
            Recompute(now);
        }
    }

    /// <summary>Leitura do sensor falhou: mantém a última boa; na <see cref="SensorFailuresToDrop"/>ª falha seguida descarta. Nunca derruba.</summary>
    public void SensorPollFailed(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_sensor.Reading is null || ++_sensorFailures < SensorFailuresToDrop) return;
            ClearSensor();
            Recompute(now);
        }
    }

    private void ClearSensor()
    {
        _sensor = new SensorState();
        _sensorFailures = 0;
        LastSensorPoll = null;
    }

    private void ClearResources()
    {
        _resources = null;
        _resourceFailures = 0;
        _resourceEval = ResourceEvaluation.None;
        LastResourcePoll = null;
    }

    /// <summary>Mantém o estado dos serviços que continuam na configuração; adiciona os novos, remove os que saíram.</summary>
    private void SyncServices(IReadOnlyList<ServiceCheck>? checks, AgentConfig config, bool reset)
    {
        var wanted = (checks ?? []).Where(c => c is not null && c.Port is > 0 and <= 65535)
            .GroupBy(c => (c.Name, c.Port)).ToDictionary(g => g.Key, g => g.First());
        foreach (var key in _services.Keys.Where(k => reset || !wanted.ContainsKey(k)).ToList()) _services.Remove(key);
        foreach (var (key, check) in wanted)
            if (!_services.ContainsKey(key)) _services[key] = new ServiceState(check, config);
    }

    /// <summary>Serviços já decididos (a histerese ainda sem estado não aparece), na ordem da configuração.</summary>
    private List<ServiceStatus> ServiceList() => (Device.Services ?? [])
        .Select(c => c is null ? null : _services.GetValueOrDefault((c.Name, c.Port)))
        .OfType<ServiceState>().Distinct()
        .Where(s => s.Hysteresis.IsUp is not null)
        .Select(s => new ServiceStatus(s.Check.Name, s.Check.Port, s.Hysteresis.IsUp == true, s.LatencyMs))
        .ToList();

    public void SetPrinterState(PrinterState state, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_hysteresis.IsUp != true) return; // caiu enquanto consultava: descarta
            _printer = state;
            Recompute(now);
        }
    }

    public void SetPortDiagnosis(string diagnosis, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_hysteresis.IsUp != false) return; // voltou enquanto consultava: descarta
            _portDiagnosis = diagnosis;
            Recompute(now);
        }
    }

    /// <summary>Leitura atual para enviar, com a "chave" usada para confirmar o envio. Null se ainda Unknown.</summary>
    public (DeviceReading Reading, string Key)? CreateReading()
    {
        lock (_gate)
        {
            if (Status == DeviceStatus.Unknown) return null;
            var reading = new DeviceReading(Device.Id, Status, Reason, _quality.MedianLatencyMs,
                _quality.Count == 0 ? null : Math.Round(_quality.LossPercent, 1), Since, Details);
            return (reading, _changeKey);
        }
    }

    /// <summary>O servidor confirmou o envio desta chave.</summary>
    public void MarkReported(string key)
    {
        lock (_gate) _reportedKey = key;
    }

    private void Recompute(DateTimeOffset now)
    {
        DeviceStatus status;
        string? reason = null;
        string reasonKey = "";

        switch (_hysteresis.IsUp)
        {
            case null:
                status = DeviceStatus.Unknown;
                break;
            case false:
                status = DeviceStatus.Down;
                reason = _lastFailureReason ?? "Sem resposta";
                reasonKey = reason;
                break;
            default:
                status = DeviceStatus.Up;
                var servicesDown = ServiceList().Where(s => !s.Up).ToList();
                var degradedByQuality = QualityDegraded(out var qReason, out var qKey);
                if (servicesDown.Count > 0)
                {
                    // Servidor responde, mas um serviço essencial não: para quem usa, está fora.
                    status = DeviceStatus.Down;
                    reason = servicesDown.Count == 1
                        ? $"Serviço {servicesDown[0].Name} (porta {servicesDown[0].Port}) não responde"
                        : $"Serviços {string.Join(", ", servicesDown.Select(s => s.Name))} não respondem";
                    reasonKey = reason;
                }
                else if (_sensor.Outcome.Status == DeviceStatus.Down)
                {
                    status = DeviceStatus.Down;
                    reason = _sensor.Outcome.Reason;
                    reasonKey = _sensor.Outcome.Key;
                }
                else if (degradedByQuality)
                {
                    status = DeviceStatus.Degraded;
                    reason = qReason;
                    reasonKey = qKey; // sem números: variação de latência sozinha não gera envio
                }
                else if (_resourceEval.Reason is not null)
                {
                    status = DeviceStatus.Degraded;
                    reason = _resourceEval.Reason;
                    reasonKey = "res:" + _resourceEval.Key; // sem números: variação de % sozinha não gera envio
                }
                else if (_sensor.Outcome.Status == DeviceStatus.Degraded)
                {
                    status = DeviceStatus.Degraded;
                    reason = _sensor.Outcome.Reason;
                    reasonKey = _sensor.Outcome.Key;
                }
                else if (_warning is not null)
                {
                    status = DeviceStatus.Degraded;
                    reason = _warning;
                    reasonKey = _warning;
                }
                else if (_printer is not null && PrinterClassifier.Classify(_printer) is (true, var pReason))
                {
                    status = DeviceStatus.Degraded;
                    reason = pReason;
                    reasonKey = pReason!;
                }
                break;
        }

        Details = BuildDetails(status);
        if (status != Status) Since = now;
        Status = status;
        Reason = reason;
        _changeKey = $"{status}|{reasonKey}|{DetailsKey(Details)}";
    }

    /// <summary>
    /// Link/porta de entrada amarelo por perda ou latência mediana alta, com histerese: entra no limite
    /// configurado e só sai quando melhora bem (perda &lt; 50 % do limite e latência &lt; 80 % do limite).
    /// </summary>
    private bool QualityDegraded(out string? reason, out string key)
    {
        reason = null;
        key = "";
        var d = Device;
        if (!(d.IsGateway || d.Category is DeviceCategory.Link or DeviceCategory.Firewall)) { _qualityBad = false; return false; }
        if (_quality.Count < MinSamplesForDegraded) { _qualityBad = false; return false; }

        var loss = _quality.LossPercent;
        var median = _quality.MedianLatencyMs;
        var lossLimit = _config.DegradedLossPercent;
        var latLimit = _config.DegradedLatencyMs;
        var lossFactor = _qualityBad ? LossRecoverFactor : 1.0;
        var latFactor = _qualityBad ? LatencyRecoverFactor : 1.0;
        var lossBad = lossLimit > 0 && loss >= lossLimit * lossFactor;
        var latBad = latLimit > 0 && median >= latLimit * latFactor;
        _qualityBad = lossBad || latBad;
        var ci = CultureInfo.InvariantCulture;

        if (lossBad)
        {
            reason = median is { } m
                ? string.Format(ci, "Perda de {0:0}% · latência {1:0} ms", loss, m)
                : string.Format(ci, "Perda de {0:0}%", loss);
            key = "loss";
            return true;
        }
        if (latBad)
        {
            reason = _quality.JitterMs is { } j && j >= 30
                ? string.Format(ci, "Latência alta ({0:0} ms, variação {1:0} ms)", median, j)
                : string.Format(ci, "Latência alta ({0:0} ms)", median);
            key = "latency";
            return true;
        }
        return false;
    }

    private DeviceDetails? BuildDetails(DeviceStatus status)
    {
        if (_hysteresis.IsUp != true)
            return status == DeviceStatus.Down && _portDiagnosis is not null ? new DeviceDetails(PortDiagnosis: _portDiagnosis) : null;
        var services = ServiceList();
        var hasPrinter = _printer is not null && (_printer.Alerts.Count > 0 || _printer.Supplies.Count > 0);
        var sensor = _sensor.Reading;
        if (!hasPrinter && services.Count == 0 && _resources is null && sensor is null && _system is null && _traffic is null) return null;
        return new DeviceDetails(
            PrinterAlerts: hasPrinter && _printer!.Alerts.Count > 0 ? _printer.Alerts : null,
            Supplies: hasPrinter && _printer!.Supplies.Count > 0 ? _printer.Supplies : null,
            Services: services.Count > 0 ? services : null,
            Resources: _resources,
            Power: sensor?.Power,
            TemperatureC: sensor?.TemperatureC,
            System: _system,
            Traffic: _traffic);
    }

    /// <summary>O que, nos detalhes, justifica um envio. Latência de serviço e % de recursos ficam de fora
    /// (vão no snapshot a cada 30 s); só a presença da leitura de recursos conta.</summary>
    private static string DetailsKey(DeviceDetails? d) => d is null
        ? ""
        : string.Join(";", d.PrinterAlerts ?? []) + "|" +
          string.Join(";", (d.Supplies ?? []).Select(s => $"{s.Name}={s.Percent}")) + "|" + d.PortDiagnosis + "|" +
          string.Join(";", (d.Services ?? []).Select(s => $"{s.Name}:{s.Port}={(s.Up ? 1 : 0)}")) + "|" +
          (d.Resources is null ? "" : "r") + "|" +
          (d.Power is { } p ? $"{p.OnBattery}:{p.BatteryStatus}" : "") + "|" +
          (d.TemperatureC is null ? "" : "t") + "|" +
          (d.System is { } sy ? $"{sy.Firmware}:{sy.Model}:{sy.BootAt?.ToUnixTimeSeconds()}:{sy.Description?.Length}" : "") + "|" +
          (d.Traffic is null ? "" : "tr"); // valores do tráfego vão no snapshot a cada 30 s

    /// <summary>Cria histerese com novos limites já no estado atual.</summary>
    private static Hysteresis Seed(AgentConfig c, bool? isUp)
    {
        var h = new Hysteresis(c.FailuresToDown, c.SuccessesToUp);
        if (isUp == true) h.Record(true);
        else if (isUp == false)
            for (var i = 0; i < Math.Max(1, c.FailuresToDown); i++) h.Record(false);
        return h;
    }
}

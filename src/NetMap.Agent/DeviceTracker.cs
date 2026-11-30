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

    public DeviceTracker(AgentDevice device, AgentConfig config, DateTimeOffset now)
    {
        Device = device;
        _config = config;
        _hysteresis = new Hysteresis(config.FailuresToDown, config.SuccessesToUp);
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

            if (config.FailuresToDown != _config.FailuresToDown || config.SuccessesToUp != _config.SuccessesToUp)
                _hysteresis = Seed(config, _hysteresis.IsUp);

            if (device.Uplink != Device.Uplink) { _portDiagnosis = null; LastPortDiagnosis = null; }
            if (device.Snmp != Device.Snmp || device.Category != Device.Category) { _printer = null; LastPrinterPoll = null; }

            Device = device;
            _config = config;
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
            }
            else if (changed && _hysteresis.IsUp == true)
            {
                _portDiagnosis = null;
                LastPortDiagnosis = null;
                LastPrinterPoll = null; // voltou: lê a impressora na próxima oportunidade
            }
            Recompute(now);
            return changed && _hysteresis.IsUp == false;
        }
    }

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
                if (QualityDegraded(out var qReason, out var qKey))
                {
                    status = DeviceStatus.Degraded;
                    reason = qReason;
                    reasonKey = qKey; // sem números: variação de latência sozinha não gera envio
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
        if (status == DeviceStatus.Down)
            return _portDiagnosis is null ? null : new DeviceDetails(PortDiagnosis: _portDiagnosis);
        if (_printer is null || (_printer.Alerts.Count == 0 && _printer.Supplies.Count == 0)) return null;
        return new DeviceDetails(
            PrinterAlerts: _printer.Alerts.Count > 0 ? _printer.Alerts : null,
            Supplies: _printer.Supplies.Count > 0 ? _printer.Supplies : null);
    }

    private static string DetailsKey(DeviceDetails? d) => d is null
        ? ""
        : string.Join(";", d.PrinterAlerts ?? []) + "|" +
          string.Join(";", (d.Supplies ?? []).Select(s => $"{s.Name}={s.Percent}")) + "|" + d.PortDiagnosis;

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

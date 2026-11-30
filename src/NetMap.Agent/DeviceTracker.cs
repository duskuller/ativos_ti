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

    private readonly object _gate = new();
    private readonly QualityWindow _quality = new(QualityWindowSize);
    private Hysteresis _hysteresis;
    private AgentConfig _config;
    private string? _lastFailureReason;
    private PrinterState? _printer;
    private string? _portDiagnosis;
    private string _changeKey = "";
    private string? _reportedKey;
    private int _snmpBusy;
    private int _portBusy;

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
            _quality.Add(r.Success ? r.LatencyMs ?? 0 : null);
            if (!r.Success) _lastFailureReason = r.FailureReason;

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
            var reading = new DeviceReading(Device.Id, Status, Reason, _quality.AvgLatencyMs,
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

    private bool QualityDegraded(out string? reason, out string key)
    {
        reason = null;
        key = "";
        var d = Device;
        if (!(d.IsGateway || d.Category is DeviceCategory.Link or DeviceCategory.Firewall)) return false;
        if (_quality.Count < MinSamplesForDegraded) return false;

        var loss = _quality.LossPercent;
        var avg = _quality.AvgLatencyMs;
        var lossBad = _config.DegradedLossPercent > 0 && loss >= _config.DegradedLossPercent;
        var latBad = _config.DegradedLatencyMs > 0 && avg >= _config.DegradedLatencyMs;
        var ci = CultureInfo.InvariantCulture;

        if (lossBad)
        {
            reason = avg is { } a
                ? string.Format(ci, "Perda de {0:0}% · latência média {1:0} ms", loss, a)
                : string.Format(ci, "Perda de {0:0}%", loss);
            key = "loss";
            return true;
        }
        if (latBad)
        {
            reason = string.Format(ci, "Latência alta ({0:0} ms)", avg);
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

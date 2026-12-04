namespace NetMap.Shared;

/// <summary>
/// Histerese: evita alarme falso. Só vira DOWN após N falhas seguidas
/// e só volta a UP após M sucessos seguidos.
/// </summary>
public sealed class Hysteresis(int failuresToDown, int successesToUp)
{
    private int _fails;
    private int _oks;

    public bool? IsUp { get; private set; }

    /// <summary>Registra um resultado. Retorna true se o estado consolidado mudou.</summary>
    public bool Record(bool success)
    {
        if (success) { _oks++; _fails = 0; }
        else { _fails++; _oks = 0; }

        bool? next = IsUp;
        if (IsUp is null)
        {
            // Primeiro estado: um sucesso já basta para UP; falhas precisam do limite.
            if (success) next = true;
            else if (_fails >= failuresToDown) next = false;
        }
        else if (IsUp == true && _fails >= failuresToDown) next = false;
        else if (IsUp == false && _oks >= successesToUp) next = true;

        if (next == IsUp) return false;
        IsUp = next;
        return true;
    }
}

/// <summary>Janela deslizante para calcular perda de pacotes e latência média.</summary>
public sealed class QualityWindow(int size = 20)
{
    private readonly Queue<double?> _samples = new();

    public void Add(double? latencyMs)
    {
        _samples.Enqueue(latencyMs);
        while (_samples.Count > size) _samples.Dequeue();
    }

    public int Count => _samples.Count;

    public double LossPercent =>
        _samples.Count == 0 ? 0 : 100.0 * _samples.Count(s => s is null) / _samples.Count;

    public double? AvgLatencyMs
    {
        get
        {
            var ok = _samples.Where(s => s is not null).Select(s => s!.Value).ToList();
            return ok.Count == 0 ? null : Math.Round(ok.Average(), 1);
        }
    }
}

public static class SiteRules
{
    /// <summary>
    /// Status efetivo de um equipamento considerando o link da unidade:
    /// se a porta de entrada (gateway) está DOWN, os demais ficam "sem acesso".
    /// </summary>
    public static DeviceStatus Effective(DeviceStatus raw, bool isGateway, DeviceStatus? gatewayStatus)
    {
        if (isGateway) return raw;
        if (gatewayStatus == DeviceStatus.Down && raw is DeviceStatus.Down or DeviceStatus.Unknown)
            return DeviceStatus.Unreachable;
        return raw;
    }

    /// <summary>
    /// Status combinado dos links (operadoras) de uma unidade. Quem chama deve passar apenas os links
    /// MONITORADOS (com equipamento/sonda associado). Vazio = null (sem link monitorado);
    /// todos fora = Down (unidade sem acesso); algum fora/degradado = Degraded (ainda há caminho);
    /// todos desconhecidos = Unknown; senão Up.
    /// </summary>
    public static DeviceStatus? CombinedLink(IReadOnlyCollection<DeviceStatus> monitoredLinks)
    {
        if (monitoredLinks.Count == 0) return null;
        if (monitoredLinks.All(s => s == DeviceStatus.Down)) return DeviceStatus.Down;
        if (monitoredLinks.Any(s => s is DeviceStatus.Down or DeviceStatus.Degraded)) return DeviceStatus.Degraded;
        if (monitoredLinks.All(s => s == DeviceStatus.Unknown)) return DeviceStatus.Unknown;
        return DeviceStatus.Up;
    }

    public static SiteStatus Site(DeviceStatus? gatewayStatus, IEnumerable<DeviceStatus> effectiveStatuses)
    {
        if (gatewayStatus == DeviceStatus.Down) return SiteStatus.LinkDown;
        var list = effectiveStatuses.ToList();
        if (list.Count == 0) return SiteStatus.Unknown;
        if (list.Any(s => s is DeviceStatus.Down or DeviceStatus.Degraded)) return SiteStatus.Warning;
        if (list.All(s => s == DeviceStatus.Unknown)) return SiteStatus.Unknown;
        return SiteStatus.Ok;
    }
}

/// <summary>Decodifica hrPrinterDetectedErrorState (RFC 3805 / HOST-RESOURCES-MIB).</summary>
public static class PrinterErrors
{
    private static readonly (int Byte, int Mask, string Label, bool Severe)[] Bits =
    [
        (0, 0x80, "Papel acabando", false),
        (0, 0x40, "Sem papel", true),
        (0, 0x20, "Toner baixo", false),
        (0, 0x10, "Sem toner", true),
        (0, 0x08, "Tampa aberta", true),
        (0, 0x04, "Papel atolado", true),
        (0, 0x02, "Offline", true),
        (0, 0x01, "Manutenção solicitada", false),
        (1, 0x80, "Bandeja de entrada ausente", true),
        (1, 0x40, "Bandeja de saída ausente", true),
        (1, 0x20, "Suprimento ausente", true),
        (1, 0x10, "Bandeja de saída quase cheia", false),
        (1, 0x08, "Bandeja de saída cheia", true),
        (1, 0x04, "Bandeja de entrada vazia", true),
        (1, 0x02, "Manutenção preventiva vencida", false),
    ];

    /// <summary>Alerta grave (impede impressão) ou apenas informativo (toner baixo, papel acabando).</summary>
    public static bool IsSevere(string label) => Bits.FirstOrDefault(b => b.Label == label) is var b && (b.Label is null || b.Severe);

    public static IReadOnlyList<string> Decode(byte[] state)
    {
        var result = new List<string>();
        foreach (var (b, mask, label, _) in Bits)
            if (state.Length > b && (state[b] & mask) != 0) result.Add(label);
        return result;
    }
}

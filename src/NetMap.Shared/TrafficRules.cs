using System.Globalization;

namespace NetMap.Shared;

public enum TrafficEvent { None, Full, Normal }

/// <summary>Situação do aviso "link quase cheio": desde quando está acima do limite e se o aviso já foi dado.</summary>
public sealed record TrafficAlertState(DateTimeOffset? AboveSince, bool Full)
{
    public static readonly TrafficAlertState Normal = new(null, false);
}

/// <summary>
/// Velocidade dos links: taxa a partir dos contadores de bytes da porta (IF-MIB) e o aviso "link quase cheio"
/// (acima de <see cref="FullPercent"/>% da velocidade contratada por <see cref="FullAfter"/> seguidos; volta ao normal
/// abaixo de <see cref="ClearPercent"/>%, para não ficar avisando quando oscila perto do limite).
/// </summary>
public static class TrafficRules
{
    public const int FullPercent = 90;
    public const int ClearPercent = 75;
    public static readonly TimeSpan FullAfter = TimeSpan.FromMinutes(10);
    /// <summary>De quanto em quanto tempo o agente lê os contadores.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(60);
    /// <summary>Acima disso é leitura quebrada (nenhuma porta de link passa de 400 Gb/s).</summary>
    public const double MaxMbps = 400_000;
    public const int MaxInterfaceLength = 80;
    /// <summary>Histórico do gráfico: pontos de 5 minutos guardados por 90 dias.</summary>
    public static readonly TimeSpan BucketSize = TimeSpan.FromMinutes(5);
    public const int RetentionDays = 90;

    /// <summary>
    /// Mb/s entre duas leituras do contador de bytes. Contador de 32 bits que passou do máximo dá a volta;
    /// contador de 64 bits que voltou atrás = equipamento reiniciou (sem taxa nesta leitura).
    /// </summary>
    public static double? RateMbps(ulong previous, ulong current, double seconds, bool counter64)
    {
        if (seconds <= 0) return null;
        ulong delta;
        if (current >= previous) delta = current - previous;
        else if (!counter64 && previous <= uint.MaxValue) delta = (uint.MaxValue - previous) + current + 1;
        else return null;
        var mbps = delta * 8.0 / seconds / 1_000_000;
        return mbps > MaxMbps ? null : mbps;
    }

    /// <summary>% da velocidade contratada (arredondado); null sem velocidade cadastrada.</summary>
    public static int? Percent(double mbps, int? contractedMbps) =>
        contractedMbps is > 0 ? (int)Math.Round(mbps * 100 / contractedMbps.Value, MidpointRounding.AwayFromZero) : null;

    /// <summary>Próximo estado do aviso para o maior % (entrada ou saída) da leitura; null = sem leitura (não muda).</summary>
    public static (TrafficAlertState State, TrafficEvent Event) Evaluate(TrafficAlertState s, int? percent, DateTimeOffset now)
    {
        if (percent is not { } p) return (s, TrafficEvent.None);
        if (s.Full)
            return p < ClearPercent ? (TrafficAlertState.Normal, TrafficEvent.Normal) : (s, TrafficEvent.None);
        if (p < FullPercent) return (TrafficAlertState.Normal, TrafficEvent.None);
        var since = s.AboveSince ?? now;
        return now - since >= FullAfter
            ? (new TrafficAlertState(since, true), TrafficEvent.Full)
            : (new TrafficAlertState(since, false), TrafficEvent.None);
    }

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>"188 Mb/s", "3,3 Mb/s", "1,25 Gb/s".</summary>
    public static string FormatMbps(double mbps)
    {
        if (mbps >= 1000) return (mbps / 1000).ToString("0.##", PtBr) + " Gb/s";
        if (mbps >= 10) return Math.Round(mbps).ToString("0", PtBr) + " Mb/s";
        return Math.Round(mbps, 1, MidpointRounding.AwayFromZero).ToString("0.#", PtBr) + " Mb/s";
    }

    /// <summary>Valida o nome/número da porta do link (null = ok).</summary>
    public static string? ValidateInterface(string? name) =>
        name is { Length: > MaxInterfaceLength } ? $"Porta: no máximo {MaxInterfaceLength} caracteres." : null;
}

namespace NetMap.Agent;

/// <summary>
/// Janela deslizante das últimas N amostras (cada ping enviado = 1 amostra) para medir a qualidade de um link:
/// perda (%), latência <b>mediana</b> e variação (jitter).
/// <para>
/// Por que mediana e não média: em 4G/satélite/VPN congestionada, poucos pings muito lentos puxam a média
/// para cima e pintariam o link de amarelo sem que o usuário sinta lentidão. A mediana só sobe quando a
/// maioria dos pings está lenta. A variação (média da diferença entre pings seguidos, como no RFC 3550)
/// aparece no motivo para ajudar a diagnosticar (voz/vídeo sofrem com variação alta).
/// </para>
/// <para>Uma amostra com sucesso pode não ter latência (ex.: porta TCP recusada): conta como "não perdeu", sem tempo.</para>
/// </summary>
public sealed class LinkQuality(int size = 20)
{
    private readonly Queue<(bool Ok, double? Ms)> _samples = new();

    public int Count => _samples.Count;

    public void AddSuccess(double? ms) => Add((true, ms));
    public void AddLoss() => Add((false, null));

    private void Add((bool, double?) s)
    {
        _samples.Enqueue(s);
        while (_samples.Count > size) _samples.Dequeue();
    }

    public double LossPercent => _samples.Count == 0 ? 0 : 100.0 * _samples.Count(s => !s.Ok) / _samples.Count;

    private List<double> Latencies() => _samples.Where(s => s is { Ok: true, Ms: not null }).Select(s => s.Ms!.Value).ToList();

    public double? MedianLatencyMs
    {
        get
        {
            var l = Latencies();
            if (l.Count == 0) return null;
            l.Sort();
            var mid = l.Count / 2;
            var median = l.Count % 2 == 1 ? l[mid] : (l[mid - 1] + l[mid]) / 2;
            return Math.Round(median, 1);
        }
    }

    public double? AvgLatencyMs => Latencies() is { Count: > 0 } l ? Math.Round(l.Average(), 1) : null;

    /// <summary>Média da diferença absoluta entre latências seguidas (ms). Null com menos de 2 latências.</summary>
    public double? JitterMs
    {
        get
        {
            var l = Latencies();
            if (l.Count < 2) return null;
            double sum = 0;
            for (var i = 1; i < l.Count; i++) sum += Math.Abs(l[i] - l[i - 1]);
            return Math.Round(sum / (l.Count - 1), 1);
        }
    }
}

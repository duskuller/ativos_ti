using System.Globalization;
using NetMap.Shared;

namespace NetMap.Agent;

/// <summary>Resultado da comparação de CPU/memória/disco com os limites.</summary>
/// <param name="Bad">Itens acima do limite ("disk:C:", "cpu", "mem") — guardados para a histerese da próxima leitura.</param>
/// <param name="Reason">Texto para a tela, ex.: "Disco C: 93% · CPU 95%". Null se nada passou do limite.</param>
/// <param name="Key">Mesmo conteúdo sem números: variação de % sozinha não gera envio ao servidor.</param>
public sealed record ResourceEvaluation(IReadOnlySet<string> Bad, string? Reason, string Key)
{
    public static readonly ResourceEvaluation None = new(new HashSet<string>(), null, "");
}

/// <summary>
/// Regras de recursos de servidor (regra pura, testada). Entra em atenção quando o valor chega ao limite e só sai
/// quando cai abaixo de (limite − <see cref="ExitMargin"/>) — evita pisca-pisca com disco/CPU rondando o limite.
/// Limite ≤ 0 desliga aquele item.
/// </summary>
public static class ResourceRules
{
    public const double ExitMargin = 5;

    public static ResourceEvaluation Evaluate(ResourceUsage? usage, ResourceLimits? limits, IReadOnlySet<string> previouslyBad)
    {
        if (usage is null || limits is null) return ResourceEvaluation.None;
        var bad = new HashSet<string>();
        var keys = new List<string>();
        var parts = new List<string>();
        var ci = CultureInfo.InvariantCulture;

        bool Over(string key, double? value, int limit)
        {
            if (value is null || limit <= 0) return false;
            var threshold = previouslyBad.Contains(key) ? limit - ExitMargin : limit;
            if (value < threshold) return false;
            if (bad.Add(key)) keys.Add(key);
            return true;
        }

        foreach (var d in usage.Disks ?? [])
            if (Over("disk:" + d.Name, d.Percent, limits.DiskPercent))
                parts.Add(string.Format(ci, "Disco {0} {1:0}%", d.Name, Math.Floor(d.Percent)));
        if (Over("cpu", usage.CpuPercent, limits.CpuPercent))
            parts.Add(string.Format(ci, "CPU {0:0}%", Math.Floor(usage.CpuPercent!.Value)));
        if (Over("mem", usage.MemoryPercent, limits.MemoryPercent))
            parts.Add(string.Format(ci, "Memória {0:0}%", Math.Floor(usage.MemoryPercent!.Value)));

        return parts.Count == 0
            ? ResourceEvaluation.None
            : new ResourceEvaluation(bad, string.Join(" · ", parts), string.Join("|", keys));
    }
}

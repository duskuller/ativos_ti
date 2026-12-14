namespace NetMap.Shared;

/// <summary>Regras de saúde do PC a partir do coletor: disco quase cheio e proteção (antivírus/firewall).</summary>
public static class MachineHealth
{
    /// <summary>Disco com 90% ou mais usado = quase cheio (alerta).</summary>
    public const double DiskFullPercent = 90;
    /// <summary>O alerta só "volta ao normal" abaixo de 85%: evita avisos repetidos com o disco oscilando perto de 90%.</summary>
    public const double DiskOkPercent = 85;
    /// <summary>Vacinas do antivírus com mais de 3 dias = desatualizado.</summary>
    public static readonly TimeSpan SignaturesStaleAfter = TimeSpan.FromDays(3);

    public static double? UsedPercent(DiskInfo d) =>
        d.SizeGb is { } size && size > 0 && double.IsFinite(size) && d.FreeGb is { } free && double.IsFinite(free)
            ? Math.Round(Math.Clamp((size - free) / size * 100, 0, 100), 1)
            : null;

    /// <summary>Disco mais cheio (null se nenhum tem tamanho conhecido).</summary>
    public static DiskInfo? Fullest(IEnumerable<DiskInfo>? disks) =>
        disks?.Where(d => UsedPercent(d) is not null).OrderByDescending(d => UsedPercent(d)).FirstOrDefault();

    public static bool IsFull(DiskInfo d) => UsedPercent(d) >= DiskFullPercent;

    /// <summary>
    /// Discos em alerta depois desta coleta: entra com 90%+; quem já estava em alerta só sai abaixo de 85%
    /// (ou quando o disco some da lista).
    /// </summary>
    public static List<string> NextAlerted(IEnumerable<string>? alerted, IEnumerable<DiskInfo>? disks)
    {
        var before = new HashSet<string>(alerted ?? [], StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var d in disks ?? [])
        {
            if (UsedPercent(d) is not { } used) { if (before.Contains(d.Drive)) result.Add(d.Drive); continue; }
            if (used >= DiskFullPercent || (before.Contains(d.Drive) && used >= DiskOkPercent)) result.Add(d.Drive);
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Problemas de proteção (antivírus e firewall). BitLocker fica à parte: nem toda empresa usa.</summary>
    public static List<string> ProtectionIssues(SecurityInfo? s, DateTimeOffset collectedAt)
    {
        var list = new List<string>();
        if (s is null) return list;
        if (s.AntivirusEnabled == false) list.Add("Antivírus desligado");
        else
        {
            if (s.RealTimeProtection == false) list.Add("Proteção em tempo real desligada");
            if (s.SignaturesUpToDate == false
                || s.SignaturesUpdatedAt is { } at && collectedAt - at > SignaturesStaleAfter)
                list.Add("Antivírus desatualizado");
        }
        if (s.FirewallEnabled == false)
            list.Add(s.FirewallOffProfiles is { Count: > 0 } p ? $"Firewall desligado ({string.Join(", ", p)})" : "Firewall desligado");
        return list;
    }
}

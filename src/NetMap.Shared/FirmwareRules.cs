using System.Text.RegularExpressions;

namespace NetMap.Shared;

/// <summary>Resultado da comparação do firmware com a versão recomendada cadastrada para o modelo.</summary>
public enum FirmwareCheck { NoBaseline, Unknown, UpToDate, Outdated, Newer }

/// <summary>Versão recomendada: vale para equipamentos cujo modelo ou descrição SNMP contém <see cref="Match"/>.</summary>
public sealed record FirmwareBaselineRule(string Match, string Recommended);

/// <summary>Firmware de equipamentos de rede (switches, antenas...): extrair a versão, comparar e escolher a regra.</summary>
public static partial class FirmwareRules
{
    /// <summary>Equipamento sem reiniciar há tanto tempo aparece em destaque no relatório.</summary>
    public const int LongUptimeDays = 90;

    [GeneratedRegex(@"(?:\bversion|\bver\.?|\bfirmware|\bfw|\bsoftware|\bsw)\s*[:=]?\s*v?(?<v>\d[\w.\-()]*)", RegexOptions.IgnoreCase)]
    private static partial Regex Labeled();
    [GeneratedRegex(@"\bv(?<v>\d+(?:\.\d+)+[\w.\-()]*)", RegexOptions.IgnoreCase)]
    private static partial Regex Prefixed();
    [GeneratedRegex(@"(?<!\d)(?<v>\d+\.\d+(?:\.\d+)*(?:[\-_][\w.]+)?)(?!\d)")]
    private static partial Regex Dotted();
    [GeneratedRegex(@"\d+|[A-Za-z]+")]
    private static partial Regex Tokens();

    /// <summary>Versão de firmware dentro do sysDescr (ex.: "Cisco IOS ... Version 15.2(4)E10, ..." → "15.2(4)E10").</summary>
    public static string? ExtractVersion(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        foreach (var re in new[] { Labeled(), Prefixed(), Dotted() })
        {
            var m = re.Match(description);
            if (!m.Success) continue;
            var v = m.Groups["v"].Value.TrimEnd('.', ',', ';', ':', '-', '_');
            // Parêntese sem par no fim (ex.: "(build 123" cortado) não faz parte da versão.
            while (v.EndsWith('(') || v.Count(c => c == '(') < v.Count(c => c == ')') && v.EndsWith(')')) v = v[..^1];
            if (v.Length > 0 && v.Length <= 60) return v;
        }
        return null;
    }

    /// <summary>
    /// Compara versões por partes (números como número, letras como texto): "6.49.10" &gt; "6.49.8", "15.2(7)E8" &gt; "15.2(4)E10".
    /// Null se alguma não tem número.
    /// </summary>
    public static int? Compare(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return null;
        var ta = Tokens().Matches(StripV(a)).Select(m => m.Value).ToList();
        var tb = Tokens().Matches(StripV(b)).Select(m => m.Value).ToList();
        if (!ta.Any(IsNum) || !tb.Any(IsNum)) return null;
        for (var i = 0; i < Math.Max(ta.Count, tb.Count); i++)
        {
            if (i >= ta.Count) return -1;
            if (i >= tb.Count) return 1;
            int c;
            if (IsNum(ta[i]) && IsNum(tb[i]))
                c = ta[i].TrimStart('0').Length != tb[i].TrimStart('0').Length
                    ? ta[i].TrimStart('0').Length.CompareTo(tb[i].TrimStart('0').Length)
                    : string.CompareOrdinal(ta[i].TrimStart('0'), tb[i].TrimStart('0'));
            else if (IsNum(ta[i]) != IsNum(tb[i]))
                c = IsNum(ta[i]) ? 1 : -1; // "1.0.1" > "1.0.beta"
            else c = string.Compare(ta[i], tb[i], StringComparison.OrdinalIgnoreCase);
            if (c != 0) return Math.Sign(c);
        }
        return 0;
    }

    private static bool StartsWithVersion(string firmware, string recommended)
    {
        var tf = Tokens().Matches(StripV(firmware)).Select(m => m.Value).ToList();
        var tr = Tokens().Matches(StripV(recommended)).Select(m => m.Value).ToList();
        return tr.Count > 0 && tr.Any(IsNum) && tf.Count > tr.Count &&
               tr.Select((t, i) => IsNum(t) && IsNum(tf[i]) ? t.TrimStart('0') == tf[i].TrimStart('0')
                   : string.Equals(t, tf[i], StringComparison.OrdinalIgnoreCase)).All(x => x);
    }

    private static string StripV(string v) =>
        (v = v.Trim()).Length > 1 && v[0] is 'v' or 'V' && char.IsAsciiDigit(v[1]) ? v[1..] : v;

    private static bool IsNum(string t) => char.IsAsciiDigit(t[0]);

    /// <summary>Regra que vale para o equipamento: a de texto mais longo contido no modelo ou na descrição.</summary>
    public static FirmwareBaselineRule? Find(IEnumerable<FirmwareBaselineRule> rules, string? model, string? description) =>
        rules.Where(r => !string.IsNullOrWhiteSpace(r.Match) &&
                         ((model?.Contains(r.Match.Trim(), StringComparison.OrdinalIgnoreCase) ?? false) ||
                          (description?.Contains(r.Match.Trim(), StringComparison.OrdinalIgnoreCase) ?? false)))
            .OrderByDescending(r => r.Match.Trim().Length).FirstOrDefault();

    public static FirmwareCheck Evaluate(string? firmware, FirmwareBaselineRule? rule)
    {
        if (rule is null) return FirmwareCheck.NoBaseline;
        if (string.IsNullOrWhiteSpace(firmware)) return FirmwareCheck.Unknown;
        if (string.Equals(firmware.Trim(), rule.Recommended.Trim(), StringComparison.OrdinalIgnoreCase)) return FirmwareCheck.UpToDate;
        // "6.6.77.15382" com recomendada "6.6.77": mesma versão, só com o número do build.
        if (StartsWithVersion(firmware, rule.Recommended)) return FirmwareCheck.UpToDate;
        return Compare(firmware, rule.Recommended) switch
        {
            < 0 => FirmwareCheck.Outdated,
            > 0 => FirmwareCheck.Newer,
            0 => FirmwareCheck.UpToDate,
            _ => FirmwareCheck.Outdated, // sem número para comparar: diferente da recomendada
        };
    }
}

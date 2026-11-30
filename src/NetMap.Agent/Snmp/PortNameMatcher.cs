using System.Text.RegularExpressions;

namespace NetMap.Agent.Snmp;

/// <summary>
/// Acha o ifIndex de uma porta pelo nome cadastrado, aceitando abreviações
/// ("Gi1/0/12" = "GigabitEthernet1/0/12", "Fa0/1" = "FastEthernet0/1").
/// </summary>
public static partial class PortNameMatcher
{
    [GeneratedRegex(@"^([a-z][a-z\-_]*?)(\d.*)$")]
    private static partial Regex PrefixAndNumber();

    /// <summary>Ordem: igual no ifName, igual no ifDescr, abreviação no ifName, abreviação no ifDescr.</summary>
    public static int? FindIndex(string wanted, IReadOnlyDictionary<int, string> ifNames, IReadOnlyDictionary<int, string> ifDescrs)
    {
        var w = Normalize(wanted);
        if (w.Length == 0) return null;
        return Exact(w, ifNames) ?? Exact(w, ifDescrs) ?? Abbrev(w, ifNames) ?? Abbrev(w, ifDescrs);
    }

    public static bool IsMatch(string a, string b)
    {
        var x = Normalize(a);
        var y = Normalize(b);
        return x == y || AbbrevMatch(x, y);
    }

    private static int? Exact(string w, IReadOnlyDictionary<int, string> map) =>
        map.Where(kv => Normalize(kv.Value) == w).Select(kv => (int?)kv.Key).OrderBy(k => k).FirstOrDefault();

    private static int? Abbrev(string w, IReadOnlyDictionary<int, string> map) =>
        map.Where(kv => AbbrevMatch(w, Normalize(kv.Value))).Select(kv => (int?)kv.Key).OrderBy(k => k).FirstOrDefault();

    private static bool AbbrevMatch(string x, string y)
    {
        var mx = PrefixAndNumber().Match(x);
        var my = PrefixAndNumber().Match(y);
        if (!mx.Success || !my.Success) return false;
        if (mx.Groups[2].Value != my.Groups[2].Value) return false;
        var px = mx.Groups[1].Value;
        var py = my.Groups[1].Value;
        if (Math.Min(px.Length, py.Length) < 2) return false;
        return px.StartsWith(py, StringComparison.Ordinal) || py.StartsWith(px, StringComparison.Ordinal);
    }

    private static string Normalize(string s) =>
        new string(s.Trim().ToLowerInvariant().Where(c => !char.IsWhiteSpace(c)).ToArray());
}

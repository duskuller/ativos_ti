using System.Text.RegularExpressions;

namespace NetMap.Agent.Snmp;

/// <summary>
/// Acha o ifIndex de uma porta pelo nome cadastrado, aceitando o jeito que cada fabricante escreve:
/// <list type="bullet">
/// <item>Cisco: "Gi1/0/12" = "GigabitEthernet1/0/12", "Fa0/1", "Te1/1/1", "Eth1/1" (Nexus "Ethernet1/1"), "Po1" = "Port-channel1".</item>
/// <item>Huawei / H3C / HPE Comware: "GE0/0/1" = "GigabitEthernet0/0/1", "XGE0/0/1" = "XGigabitEthernet0/0/1"
/// ou "Ten-GigabitEthernet1/0/49", "BAGG1" = "Bridge-Aggregation1".</item>
/// <item>Juniper: "ge-0/0/1" = "ge0/0/1" (o hífen é ignorado), "xe-0/0/1".</item>
/// <item>HP/Aruba: nomes numéricos ("12", "1/1/12", "A1") — iguais ao cadastrado.</item>
/// <item>MikroTik: "ether1" (aceita "eth1").</item>
/// <item>TP-Link/Intelbras: "gigabitEthernet 1/0/12 : copper" (o ": copper/fiber" é ignorado).</item>
/// <item>Só o número ("12", "porta 12", "1/12"): vale se UMA única porta física termina com esse número;
/// se não, usa o número como ifIndex.</item>
/// </list>
/// </summary>
public static partial class PortNameMatcher
{
    [GeneratedRegex(@"^([a-z][a-z\-_]*?)(\d.*)$")]
    private static partial Regex PrefixAndNumber();

    [GeneratedRegex(@"\s*:\s*(copper|fiber|fibre|combo|sfp)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex MediaSuffix();

    // "12", "1/12", "porta 12", "port 1/0/12", "interface 3"
    [GeneratedRegex(@"^(?:porta|port|interface|int)?\s*(\d+(?:[/:]\d+)*)$", RegexOptions.IgnoreCase)]
    private static partial Regex NumericWanted();

    [GeneratedRegex(@"(\d+(?:[/:]\d+)*)$")]
    private static partial Regex TrailingNumber();

    /// <summary>Abreviações que não são simples "começo do nome".</summary>
    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["ge"] = "gigabitethernet",
        ["xge"] = "tengigabitethernet",
        ["xe"] = "tengigabitethernet",
        ["xgigabitethernet"] = "tengigabitethernet",
        ["tengige"] = "tengigabitethernet",
        ["bagg"] = "bridgeaggregation",
    };

    /// <summary>Interfaces lógicas: nunca são "a porta física 12".</summary>
    private static readonly string[] LogicalPrefixes =
    [
        "vlan", "vl", "loopback", "lo", "inloopback", "null", "nu", "tunnel", "tu", "portchannel", "po",
        "bridgeaggregation", "bagg", "ethtrunk", "trk", "bond", "bridge", "br", "mgmt", "management", "meth",
        "stack", "cpu", "nve", "vxlan", "gre", "eoip", "ipip", "pptp", "l2tp", "sstp", "ovpn", "wlan", "dot11radio",
        "virtualtemplate", "dialer", "sit", "veth", "docker",
    ];

    /// <summary>Ordem: igual (ifName, ifDescr), abreviação única (ifName, ifDescr), só número (ifName, ifDescr).</summary>
    public static int? FindIndex(string wanted, IReadOnlyDictionary<int, string> ifNames, IReadOnlyDictionary<int, string> ifDescrs)
    {
        var w = Normalize(wanted);
        if (w.Length == 0) return null;
        var found = Exact(w, ifNames) ?? Exact(w, ifDescrs) ?? Abbrev(w, ifNames) ?? Abbrev(w, ifDescrs);
        if (found is not null) return found;

        if (NumericWanted().Match(wanted.Trim()) is { Success: true } m)
        {
            var path = m.Groups[1].Value.Replace(':', '/');
            found = ByNumber(path, ifNames) ?? ByNumber(path, ifDescrs);
            if (found is not null) return found;
            // Último recurso: o número é o próprio ifIndex (só se o switch tem essa interface).
            if (!path.Contains('/') && int.TryParse(path, out var idx)
                && (ifNames.ContainsKey(idx) || ifDescrs.ContainsKey(idx) || (ifNames.Count == 0 && ifDescrs.Count == 0)))
                return idx;
        }
        return null;
    }

    public static bool IsMatch(string a, string b)
    {
        var x = Normalize(a);
        var y = Normalize(b);
        return x == y || AbbrevMatch(x, y);
    }

    private static int? Exact(string w, IReadOnlyDictionary<int, string> map) =>
        map.Where(kv => Normalize(kv.Value) == w).Select(kv => (int?)kv.Key).OrderBy(k => k).FirstOrDefault();

    /// <summary>Abreviação só vale se apontar para UMA interface (ex.: "Tw1/0/1" pode ser TwoGigabit ou TwentyFiveGig).</summary>
    private static int? Abbrev(string w, IReadOnlyDictionary<int, string> map) =>
        Unique(map.Where(kv => AbbrevMatch(w, Normalize(kv.Value))).Select(kv => kv.Key));

    private static int? ByNumber(string path, IReadOnlyDictionary<int, string> map) =>
        Unique(map.Where(kv =>
        {
            var n = Normalize(kv.Value);
            if (IsLogical(n) || Regex.IsMatch(n, @"\.\d+$")) return false; // VLANs, LAGs, subinterfaces (Gi0/1.100)
            var tm = TrailingNumber().Match(n);
            if (!tm.Success) return false;
            var p = tm.Groups[1].Value.Replace(':', '/');
            return p == path || p.EndsWith("/" + path, StringComparison.Ordinal);
        }).Select(kv => kv.Key));

    private static int? Unique(IEnumerable<int> keys)
    {
        var distinct = keys.Distinct().Take(2).ToList();
        return distinct.Count == 1 ? distinct[0] : null;
    }

    private static bool IsLogical(string normalized)
    {
        var m = PrefixAndNumber().Match(normalized);
        var prefix = Canon(m.Success ? m.Groups[1].Value : normalized);
        return LogicalPrefixes.Contains(prefix);
    }

    private static bool AbbrevMatch(string x, string y)
    {
        var mx = PrefixAndNumber().Match(x);
        var my = PrefixAndNumber().Match(y);
        if (!mx.Success || !my.Success) return false;
        if (mx.Groups[2].Value != my.Groups[2].Value) return false;
        var rx = mx.Groups[1].Value;
        var ry = my.Groups[1].Value;
        if (Math.Min(Strip(rx).Length, Strip(ry).Length) < 2) return false; // "G1/0/1": ambíguo demais
        var px = Canon(rx);
        var py = Canon(ry);
        return px.StartsWith(py, StringComparison.Ordinal) || py.StartsWith(px, StringComparison.Ordinal);
    }

    private static string Strip(string prefix) => prefix.Replace("-", "").Replace("_", "");

    private static string Canon(string prefix)
    {
        var p = Strip(prefix);
        return Aliases.TryGetValue(p, out var full) ? full : p;
    }

    public static string Normalize(string s)
    {
        s = MediaSuffix().Replace(s.Trim(), "");
        return new string(s.ToLowerInvariant().Where(c => !char.IsWhiteSpace(c)).ToArray());
    }
}

using System.Collections.Concurrent;
using Lextm.SharpSnmpLib;
using NetMap.Shared;

namespace NetMap.Agent.Snmp;

/// <summary>Contadores de bytes da porta lidos agora. <see cref="Counter64"/> = ifHC* (64 bits; senão ifIn/OutOctets de 32 bits).</summary>
public sealed record TrafficCounters(int Index, string? Name, ulong InOctets, ulong OutOctets, bool Counter64, double? SpeedMbps);

public interface ITrafficProbe
{
    /// <summary>Lança exceção se o equipamento não respondeu ou a porta não existe.</summary>
    Task<TrafficCounters> ReadAsync(TrafficSource source, CancellationToken ct);
}

/// <summary>
/// Tráfego da porta do roteador/firewall ligada à operadora (IF-MIB). A taxa sai da diferença entre duas leituras
/// (ver <see cref="TrafficRules.RateMbps"/>). O nome da porta → ifIndex fica em cache e é conferido a cada leitura,
/// como no diagnóstico de porta (reinício pode renumerar as interfaces).
/// </summary>
public sealed class TrafficProbe(ISnmpClient snmp, TimeProvider? time = null) : ITrafficProbe
{
    public const string IfHcInOctets = "1.3.6.1.2.1.31.1.1.1.6";
    public const string IfHcOutOctets = "1.3.6.1.2.1.31.1.1.1.10";
    public const string IfHighSpeed = "1.3.6.1.2.1.31.1.1.1.15";
    public const string IfInOctets = "1.3.6.1.2.1.2.2.1.10";
    public const string IfOutOctets = "1.3.6.1.2.1.2.2.1.16";
    public const string IfSpeed = "1.3.6.1.2.1.2.2.1.5";

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private sealed record Cached(int Index, string? Column, string? Name, DateTimeOffset At);
    private readonly ConcurrentDictionary<(string, int, string), Cached> _cache = new();

    public async Task<TrafficCounters> ReadAsync(TrafficSource src, CancellationToken ct)
    {
        var target = new SnmpTarget(src.Host, src.Snmp);
        var key = (src.Host.Trim(), src.Snmp.Port, src.Interface.Trim().ToLowerInvariant());
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var port = await ResolveAsync(target, src, key, ct)
                       ?? throw new InvalidOperationException($"Porta {src.Interface} não encontrada em {src.Host}");
            if (port.Column is not null)
            {
                var current = SnmpData.ToText(await snmp.GetAsync(target, $"{port.Column}.{port.Index}", ct));
                if (current is null || PortNameMatcher.Normalize(current) != PortNameMatcher.Normalize(port.Name ?? ""))
                {
                    _cache.TryRemove(key, out _);
                    continue;
                }
            }

            var i = port.Index;
            var hcIn = ToULong(await snmp.GetAsync(target, $"{IfHcInOctets}.{i}", ct));
            var hcOut = ToULong(await snmp.GetAsync(target, $"{IfHcOutOctets}.{i}", ct));
            bool c64 = hcIn is not null && hcOut is not null;
            ulong inO, outO;
            if (c64) { inO = hcIn!.Value; outO = hcOut!.Value; }
            else
            {
                inO = ToULong(await snmp.GetAsync(target, $"{IfInOctets}.{i}", ct)) ?? throw NotFound(src);
                outO = ToULong(await snmp.GetAsync(target, $"{IfOutOctets}.{i}", ct)) ?? throw NotFound(src);
            }
            return new TrafficCounters(i, port.Name, inO, outO, c64, await SpeedAsync(target, i, ct));
        }
        throw NotFound(src);
    }

    private static InvalidOperationException NotFound(TrafficSource s) => new($"Porta {s.Interface} não encontrada em {s.Host}");

    private async Task<double?> SpeedAsync(SnmpTarget target, int i, CancellationToken ct)
    {
        try
        {
            if (SnmpData.ToInt(await snmp.GetAsync(target, $"{IfHighSpeed}.{i}", ct)) is > 0 and var high) return high;
            if (await snmp.GetAsync(target, $"{IfSpeed}.{i}", ct) is Gauge32 g && g.ToUInt32() is > 0 and < uint.MaxValue)
                return g.ToUInt32() / 1_000_000.0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { /* velocidade é opcional */ }
        return null;
    }

    public static ulong? ToULong(ISnmpData? d) => d switch
    {
        Counter64 c => c.ToUInt64(),
        Counter32 c => c.ToUInt32(),
        Gauge32 g => g.ToUInt32(),
        _ => null,
    };

    private async Task<Cached?> ResolveAsync(SnmpTarget target, TrafficSource src, (string, int, string) key, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        if (_cache.TryGetValue(key, out var c) && now - c.At < PortDiagnoser.CacheTtl) return c;
        var names = InterfaceLister.ToMap(await snmp.WalkAsync(target, PortDiagnoser.OidIfName, ct));
        var descrs = new Dictionary<int, string>();
        var index = PortNameMatcher.FindIndex(src.Interface, names, descrs);
        if (index is null)
        {
            descrs = InterfaceLister.ToMap(await snmp.WalkAsync(target, PortDiagnoser.OidIfDescr, ct));
            index = PortNameMatcher.FindIndex(src.Interface, names, descrs);
        }
        if (index is not { } idx) return null;
        var (column, name) = names.TryGetValue(idx, out var n) ? (PortDiagnoser.OidIfName, n)
            : descrs.TryGetValue(idx, out var d) ? (PortDiagnoser.OidIfDescr, d)
            : ((string?)null, (string?)null);
        var entry = new Cached(idx, column, name, now);
        _cache[key] = entry;
        return entry;
    }
}

public interface IInterfaceLister
{
    /// <summary>Portas do equipamento. Lança exceção se não respondeu ao SNMP.</summary>
    Task<IReadOnlyList<NetInterface>> ListAsync(AgentDevice device, CancellationToken ct);
}

/// <summary>Lista as portas (ifName/ifDescr, ifAlias, ifHighSpeed, ifOperStatus) para a tela escolher a porta do link.</summary>
public sealed class InterfaceLister(ISnmpClient snmp) : IInterfaceLister
{
    public const string OidIfAlias = "1.3.6.1.2.1.31.1.1.1.18";
    public const int MaxInterfaces = 512;

    public async Task<IReadOnlyList<NetInterface>> ListAsync(AgentDevice device, CancellationToken ct)
    {
        if (device.Snmp is null) throw new InvalidOperationException("Equipamento sem SNMP configurado");
        var target = new SnmpTarget(device.Ip, device.Snmp);
        var names = await WalkMapAsync(target, PortDiagnoser.OidIfName, ct, required: false);
        var descrs = await WalkMapAsync(target, PortDiagnoser.OidIfDescr, ct, required: names.Count == 0);
        var aliases = await WalkMapAsync(target, OidIfAlias, ct, required: false);
        var speeds = await WalkIntAsync(target, TrafficProbe.IfHighSpeed, ct);
        var oper = await WalkIntAsync(target, PortDiagnoser.OidIfOperStatus, ct);

        return names.Keys.Union(descrs.Keys).Order().Take(MaxInterfaces)
            .Select(i =>
            {
                var name = names.TryGetValue(i, out var n) && !string.IsNullOrWhiteSpace(n) ? n : descrs.GetValueOrDefault(i);
                if (string.IsNullOrWhiteSpace(name)) return null;
                var alias = aliases.GetValueOrDefault(i);
                return new NetInterface(i, Cut(name)!, string.IsNullOrWhiteSpace(alias) || alias == name ? null : Cut(alias),
                    speeds.TryGetValue(i, out var s) && s > 0 ? s : null,
                    oper.TryGetValue(i, out var o) ? o == 1 : null);
            })
            .Where(x => x is not null).Select(x => x!).ToList();
    }

    private static string? Cut(string? s) => s is null ? null : s.Length <= TrafficRules.MaxInterfaceLength ? s : s[..TrafficRules.MaxInterfaceLength];

    private async Task<Dictionary<int, string>> WalkMapAsync(SnmpTarget t, string oid, CancellationToken ct, bool required)
    {
        try { return ToMap(await snmp.WalkAsync(t, oid, ct)); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch when (!required) { return []; }
    }

    private async Task<Dictionary<int, int>> WalkIntAsync(SnmpTarget t, string oid, CancellationToken ct)
    {
        try
        {
            var map = new Dictionary<int, int>();
            foreach (var v in await snmp.WalkAsync(t, oid, ct))
                if (SnmpData.ToInt(v.Data) is { } x) map[SnmpData.LastIndex(v)] = x;
            return map;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return []; }
    }

    public static Dictionary<int, string> ToMap(IReadOnlyList<Variable> rows)
    {
        var map = new Dictionary<int, string>();
        foreach (var v in rows)
            if (SnmpData.ToText(v.Data) is { } s && !string.IsNullOrWhiteSpace(s)) map[SnmpData.LastIndex(v)] = s.Trim();
        return map;
    }
}

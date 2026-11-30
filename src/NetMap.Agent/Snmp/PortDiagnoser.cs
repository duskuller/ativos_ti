using System.Collections.Concurrent;
using NetMap.Shared;

namespace NetMap.Agent.Snmp;

public interface IPortDiagnoser
{
    /// <summary>Consulta a porta do switch e devolve o texto do diagnóstico (nunca lança, exceto cancelamento).</summary>
    Task<string> DiagnoseAsync(UplinkPort uplink, CancellationToken ct);
}

public sealed class PortDiagnoser(ISnmpClient snmp) : IPortDiagnoser
{
    public const string OidIfName = "1.3.6.1.2.1.31.1.1.1.1";
    public const string OidIfDescr = "1.3.6.1.2.1.2.2.1.2";
    public const string OidIfOperStatus = "1.3.6.1.2.1.2.2.1.8";

    // (ip do switch, nome da porta) → ifIndex. Evita percorrer a tabela toda a cada consulta.
    private readonly ConcurrentDictionary<(string, string), int> _indexCache = new();

    public async Task<string> DiagnoseAsync(UplinkPort u, CancellationToken ct)
    {
        var target = new SnmpTarget(u.SwitchIp, u.Snmp);
        var unreachable = $"Não foi possível consultar o switch {u.SwitchName}";
        var notFound = $"Porta {u.Port} não encontrada no switch {u.SwitchName}";
        try
        {
            var index = await ResolveIndexAsync(target, u, ct);
            if (index is null) return notFound;

            var status = SnmpData.ToInt(await snmp.GetAsync(target, $"{OidIfOperStatus}.{index}", ct));
            if (status is null)
            {
                _indexCache.TryRemove(Key(u), out _); // o switch pode ter renumerado as portas
                return notFound;
            }
            return Describe(u, status.Value);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            return unreachable;
        }
    }

    /// <summary>Texto para o ifOperStatus (1 up, 2 down, 3 testing, 4 unknown, 5 dormant, 6 notPresent, 7 lowerLayerDown).</summary>
    public static string Describe(UplinkPort u, int ifOperStatus) => ifOperStatus switch
    {
        1 => $"Porta {u.Port} do switch {u.SwitchName} ativa, mas o equipamento não responde → provável travamento ou IP alterado",
        2 or 6 or 7 => $"Porta {u.Port} do switch {u.SwitchName} sem link → equipamento desligado ou cabo desconectado",
        _ => $"Porta {u.Port} do switch {u.SwitchName} em estado {StatusName(ifOperStatus)}",
    };

    private static string StatusName(int s) => s switch
    {
        3 => "de teste", 5 => "dormente", _ => "desconhecido",
    };

    private async Task<int?> ResolveIndexAsync(SnmpTarget target, UplinkPort u, CancellationToken ct)
    {
        var port = u.Port.Trim();
        if (port.Length > 0 && port.All(char.IsAsciiDigit)) return int.Parse(port);
        if (_indexCache.TryGetValue(Key(u), out var cached)) return cached;

        // ifName (IF-MIB, nomes curtos tipo Gi1/0/12) pode não existir em switches antigos/v1.
        Dictionary<int, string> names = [], descrs = [];
        Exception? nameError = null;
        try { names = ToMap(await snmp.WalkAsync(target, OidIfName, ct)); }
        catch (Exception ex) when (ex is not OperationCanceledException) { nameError = ex; }

        var index = PortNameMatcher.FindIndex(port, names, descrs);
        if (index is null)
        {
            try { descrs = ToMap(await snmp.WalkAsync(target, OidIfDescr, ct)); }
            catch (Exception ex) when (nameError is null && ex is not OperationCanceledException) { /* ifName respondeu; segue sem ifDescr */ }
            index = PortNameMatcher.FindIndex(port, names, descrs);
        }

        if (index is { } i) _indexCache[Key(u)] = i;
        return index;
    }

    private static (string, string) Key(UplinkPort u) => (u.SwitchIp, u.Port.Trim().ToLowerInvariant());

    private static Dictionary<int, string> ToMap(IReadOnlyList<Lextm.SharpSnmpLib.Variable> rows)
    {
        var map = new Dictionary<int, string>();
        foreach (var v in rows)
            if (SnmpData.ToText(v.Data) is { } t) map[SnmpData.LastIndex(v)] = t;
        return map;
    }
}

using System.Collections.Concurrent;
using NetMap.Shared;

namespace NetMap.Agent.Snmp;

public interface IPortDiagnoser
{
    /// <summary>Consulta a porta do switch e devolve o texto do diagnóstico (nunca lança, exceto cancelamento).</summary>
    Task<string> DiagnoseAsync(UplinkPort uplink, CancellationToken ct);
}

/// <summary>
/// Diagnóstico "por que caiu?" lendo a porta do switch onde o equipamento está ligado (IF-MIB).
/// <para>
/// O nome da porta → ifIndex é guardado em cache (ler a tabela de nomes de um empilhamento de 400 portas
/// por VPN custa dezenas de pedidos). O cache é <b>conferido a cada uso</b>: junto com o estado, o agente
/// lê o nome da interface naquele ifIndex; se mudou (switch reiniciou/empilhamento renumerou as portas,
/// módulo trocado), a tabela é lida de novo. Sem isso, o diagnóstico poderia falar da porta errada.
/// O cache também expira em <see cref="CacheTtl"/>.
/// </para>
/// </summary>
public sealed class PortDiagnoser(ISnmpClient snmp, TimeProvider? time = null) : IPortDiagnoser
{
    public const string OidIfName = "1.3.6.1.2.1.31.1.1.1.1";
    public const string OidIfDescr = "1.3.6.1.2.1.2.2.1.2";
    public const string OidIfAdminStatus = "1.3.6.1.2.1.2.2.1.7";
    public const string OidIfOperStatus = "1.3.6.1.2.1.2.2.1.8";

    public static readonly TimeSpan CacheTtl = TimeSpan.FromHours(6);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>ifIndex, de qual coluna veio o nome (ifName/ifDescr) e o nome lido naquele momento.</summary>
    private sealed record CachedPort(int Index, string? Column, string? Name, DateTimeOffset At);

    // (ip do switch, porta do switch SNMP, nome da porta) → ifIndex.
    private readonly ConcurrentDictionary<(string, int, string), CachedPort> _indexCache = new();

    public async Task<string> DiagnoseAsync(UplinkPort u, CancellationToken ct)
    {
        var target = new SnmpTarget(u.SwitchIp, u.Snmp);
        var unreachable = $"Não foi possível consultar o switch {u.SwitchName}";
        var notFound = $"Porta {u.Port} não encontrada no switch {u.SwitchName}";
        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var port = await ResolveAsync(target, u, ct);
                if (port is null) return notFound;

                // Confere se o ifIndex ainda é a mesma porta (renumeração após reinício/empilhamento).
                if (port.Column is not null)
                {
                    var current = SnmpData.ToText(await snmp.GetAsync(target, $"{port.Column}.{port.Index}", ct));
                    if (current is null || PortNameMatcher.Normalize(current) != PortNameMatcher.Normalize(port.Name ?? ""))
                    {
                        _indexCache.TryRemove(Key(u), out _);
                        continue;
                    }
                }

                var oper = SnmpData.ToInt(await snmp.GetAsync(target, $"{OidIfOperStatus}.{port.Index}", ct));
                if (oper is null)
                {
                    _indexCache.TryRemove(Key(u), out _); // a interface sumiu: lê a tabela de novo
                    continue;
                }
                int? admin = null;
                if (oper != 1)
                {
                    try { admin = SnmpData.ToInt(await snmp.GetAsync(target, $"{OidIfAdminStatus}.{port.Index}", ct)); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { /* opcional */ }
                }
                return Describe(u, oper.Value, admin);
            }
            return notFound;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            return unreachable;
        }
    }

    /// <summary>
    /// Texto para o ifOperStatus (1 up, 2 down, 3 testing, 4 unknown, 5 dormant, 6 notPresent, 7 lowerLayerDown)
    /// e ifAdminStatus (1 up, 2 down = desativada por configuração, 3 testing).
    /// </summary>
    public static string Describe(UplinkPort u, int ifOperStatus, int? ifAdminStatus = null)
    {
        if (ifOperStatus != 1 && ifAdminStatus == 2)
            return $"Porta {u.Port} do switch {u.SwitchName} desativada na configuração do switch (shutdown)";
        return ifOperStatus switch
        {
            1 => $"Porta {u.Port} do switch {u.SwitchName} ativa, mas o equipamento não responde → provável travamento ou IP alterado",
            2 or 7 => $"Porta {u.Port} do switch {u.SwitchName} sem link → equipamento desligado ou cabo desconectado",
            6 => $"Porta {u.Port} do switch {u.SwitchName} sem módulo/transceptor (SFP) presente",
            _ => $"Porta {u.Port} do switch {u.SwitchName} em estado {StatusName(ifOperStatus)}",
        };
    }

    private static string StatusName(int s) => s switch
    {
        3 => "de teste", 5 => "dormente", _ => "desconhecido",
    };

    private async Task<CachedPort?> ResolveAsync(SnmpTarget target, UplinkPort u, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        if (_indexCache.TryGetValue(Key(u), out var cached) && now - cached.At < CacheTtl) return cached;

        var port = u.Port.Trim();
        // ifName (IF-MIB ifXTable, nomes curtos tipo Gi1/0/12) não existe em switches antigos/baratos:
        // aí a leitura volta vazia e usamos ifDescr. Exceção = switch não respondeu (vira "não foi possível consultar").
        var names = ToMap(await snmp.WalkAsync(target, OidIfName, ct));
        var descrs = new Dictionary<int, string>();
        var index = PortNameMatcher.FindIndex(port, names, descrs);
        if (index is null)
        {
            descrs = ToMap(await snmp.WalkAsync(target, OidIfDescr, ct));
            index = PortNameMatcher.FindIndex(port, names, descrs);
        }
        if (index is not { } idx) return null;

        // Guarda o nome que está nesse ifIndex agora, para conferir nas próximas vezes.
        var (column, name) = names.TryGetValue(idx, out var n) ? (OidIfName, n)
            : descrs.TryGetValue(idx, out var d) ? (OidIfDescr, d)
            : ((string?)null, (string?)null); // ifIndex direto, sem nome para conferir

        var entry = new CachedPort(idx, column, name, now);
        _indexCache[Key(u)] = entry;
        return entry;
    }

    private static (string, int, string) Key(UplinkPort u) =>
        (u.SwitchIp.Trim(), u.Snmp.Port, u.Port.Trim().ToLowerInvariant());

    private static Dictionary<int, string> ToMap(IReadOnlyList<Lextm.SharpSnmpLib.Variable> rows)
    {
        var map = new Dictionary<int, string>();
        foreach (var v in rows)
            if (SnmpData.ToText(v.Data) is { } t) map[SnmpData.LastIndex(v)] = t;
        return map;
    }
}

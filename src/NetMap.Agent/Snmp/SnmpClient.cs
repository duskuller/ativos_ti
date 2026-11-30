using System.Net;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Microsoft.Extensions.Options;
using NetMap.Agent.Checkers;

namespace NetMap.Agent.Snmp;

/// <summary>
/// SNMP v1/v2c, 100 % assíncrono (não prende threads do pool enquanto espera resposta UDP).
/// <list type="bullet">
/// <item>Cada pedido tem timeout próprio (<see cref="AgentOptions.SnmpTimeoutMs"/>) e é repetido
/// <see cref="AgentOptions.SnmpRetries"/> vez(es): UDP perde pacotes em VPN e uma tabela de 400 portas
/// precisa de dezenas de pedidos — sem repetição, uma única perda estragaria a leitura toda.</item>
/// <item>Tabelas: v2c usa GETBULK (<see cref="AgentOptions.SnmpMaxRepetitions"/> linhas por pedido — ~10× menos
/// idas e voltas que GETNEXT); v1 usa GETNEXT.</item>
/// <item>Proteção contra equipamento com SNMP defeituoso que repete OIDs (laço infinito) e limite de linhas.</item>
/// </list>
/// </summary>
public sealed class SnmpClient(IOptions<AgentOptions> options, IHostResolver resolver) : ISnmpClient
{
    public const int MaxRows = 20000;

    public async Task<ISnmpData?> GetAsync(SnmpTarget target, string oid, CancellationToken ct)
    {
        var ep = await EndpointAsync(target, ct);
        var pdu = await RequestAsync(target, ep, id => new GetRequestMessage(id, Version(target), Community(target),
            [new Variable(new ObjectIdentifier(oid))]), ct);
        if (pdu is null) return null; // v1 noSuchName
        var data = pdu.Variables.Count > 0 ? pdu.Variables[0].Data : null;
        return SnmpData.IsMissing(data) ? null : data;
    }

    public async Task<IReadOnlyList<Variable>> WalkAsync(SnmpTarget target, string rootOid, CancellationToken ct)
    {
        var ep = await EndpointAsync(target, ct);
        var root = new ObjectIdentifier(rootOid);
        var rootPrefix = rootOid + ".";
        var o = options.Value;
        var bulk = target.Settings.Version != 1;
        var list = new List<Variable>();
        var current = root;

        while (list.Count < MaxRows)
        {
            var from = current;
            var pdu = await RequestAsync(target, ep, id => bulk
                ? new GetBulkRequestMessage(id, VersionCode.V2, Community(target), 0, Math.Clamp(o.SnmpMaxRepetitions, 1, 50),
                    [new Variable(from)])
                : new GetNextRequestMessage(id, VersionCode.V1, Community(target), [new Variable(from)]), ct);
            if (pdu is null || pdu.Variables.Count == 0) break; // v1: noSuchName = fim da MIB

            var advanced = false;
            foreach (var v in pdu.Variables)
            {
                if (v.Data.TypeCode == SnmpType.EndOfMibView || !v.Id.ToString().StartsWith(rootPrefix, StringComparison.Ordinal))
                    return Clean(list);
                if (v.Id.CompareTo(current) <= 0) return Clean(list); // OID não avançou: agente defeituoso
                list.Add(v);
                current = v.Id;
                advanced = true;
            }
            if (!advanced) break;
        }
        return Clean(list);
    }

    private static IReadOnlyList<Variable> Clean(List<Variable> list) => list.Where(v => !SnmpData.IsMissing(v.Data)).ToList();

    /// <summary>Envia o pedido com timeout e repetições. Null = erro noSuchName (SNMP v1). Lança <see cref="System.TimeoutException"/> se ninguém respondeu.</summary>
    private async Task<ISnmpPdu?> RequestAsync(SnmpTarget target, IPEndPoint ep, Func<int, ISnmpMessage> build, CancellationToken ct)
    {
        var o = options.Value;
        var attempts = 1 + Math.Clamp(o.SnmpRetries, 0, 5);
        for (var i = 0; i < attempts; i++)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Math.Max(100, o.SnmpTimeoutMs));
            try
            {
                var request = build(Random.Shared.Next(1, int.MaxValue));
                var response = await request.GetResponseAsync(ep, cts.Token);
                var pdu = response.Pdu();
                var status = pdu.ErrorStatus.ToInt32();
                if (status == (int)ErrorCode.NoError) return pdu;
                if (status == (int)ErrorCode.NoSuchName) return null;
                throw new InvalidOperationException($"SNMP de {target.Host} respondeu erro {(ErrorCode)status}");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // sem resposta neste tempo: tenta de novo
            }
            catch (System.Net.Sockets.SocketException) when (i < attempts - 1)
            {
                // ex.: ICMP port unreachable (SNMP desligado) — tenta de novo, depois desiste
            }
        }
        throw new System.TimeoutException($"SNMP sem resposta de {target.Host} (community, versão ou ACL?)");
    }

    private static VersionCode Version(SnmpTarget t) => t.Settings.Version == 1 ? VersionCode.V1 : VersionCode.V2;

    // OctetString(string) usa UTF-8: communities com caracteres especiais (@ # ! ç) funcionam como digitadas.
    private static OctetString Community(SnmpTarget t) => new(t.Settings.Community ?? "public");

    private async Task<IPEndPoint> EndpointAsync(SnmpTarget t, CancellationToken ct)
    {
        var port = t.Settings.Port is > 0 and <= 65535 ? t.Settings.Port : 161;
        var ip = await resolver.ResolveAsync(t.Host, ct);
        return new IPEndPoint(ip, port);
    }
}

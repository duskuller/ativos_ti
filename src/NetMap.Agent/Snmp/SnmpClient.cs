using System.Net;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Microsoft.Extensions.Options;

namespace NetMap.Agent.Snmp;

public sealed class SnmpClient(IOptions<AgentOptions> options) : ISnmpClient
{
    public async Task<ISnmpData?> GetAsync(SnmpTarget target, string oid, CancellationToken ct)
    {
        var ep = await EndpointAsync(target, ct);
        var timeout = TimeSpan.FromMilliseconds(options.Value.SnmpTimeoutMs);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            var result = await Messenger.GetAsync(Version(target), ep, new OctetString(target.Settings.Community),
                    [new Variable(new ObjectIdentifier(oid))], cts.Token)
                .WaitAsync(timeout, ct);
            var data = result.Count > 0 ? result[0].Data : null;
            return SnmpData.IsMissing(data) ? null : data;
        }
        catch (ErrorException ex) when (IsNoSuchName(ex))
        {
            return null; // SNMP v1: OID inexistente vem como erro noSuchName.
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new System.TimeoutException($"SNMP sem resposta de {target.Host}");
        }
    }

    public async Task<IReadOnlyList<Variable>> WalkAsync(SnmpTarget target, string rootOid, CancellationToken ct)
    {
        var ep = await EndpointAsync(target, ct);
        var timeoutMs = options.Value.SnmpTimeoutMs;
        // A versão síncrona aplica o timeout a cada pedido (GETNEXT): equipamento fora responde rápido
        // com timeout, e uma tabela grande não estoura um prazo total.
        return await Task.Run(() =>
        {
            var list = new List<Variable>();
            try
            {
                Messenger.Walk(Version(target), ep, new OctetString(target.Settings.Community),
                    new ObjectIdentifier(rootOid), list, timeoutMs, WalkMode.WithinSubtree);
            }
            catch (Lextm.SharpSnmpLib.Messaging.TimeoutException)
            {
                // Tabela incompleta não serve (ex.: porta "não encontrada" por engano): trata como sem resposta.
                throw new System.TimeoutException($"SNMP sem resposta de {target.Host}");
            }
            catch (ErrorException ex) when (IsNoSuchName(ex))
            {
                // SNMP v1: fim da MIB.
            }
            return (IReadOnlyList<Variable>)list.Where(v => !SnmpData.IsMissing(v.Data)).ToList();
        }, ct);
    }

    private static VersionCode Version(SnmpTarget t) => t.Settings.Version == 1 ? VersionCode.V1 : VersionCode.V2;

    private static bool IsNoSuchName(ErrorException ex) =>
        ex.Body is ISnmpMessage m && m.Pdu().ErrorStatus.ToInt32() == (int)ErrorCode.NoSuchName;

    private static async Task<IPEndPoint> EndpointAsync(SnmpTarget t, CancellationToken ct)
    {
        var port = t.Settings.Port <= 0 ? 161 : t.Settings.Port;
        if (IPAddress.TryParse(t.Host, out var ip)) return new IPEndPoint(ip, port);
        var addrs = await Dns.GetHostAddressesAsync(t.Host, ct);
        var v4 = addrs.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) ?? addrs.First();
        return new IPEndPoint(v4, port);
    }
}

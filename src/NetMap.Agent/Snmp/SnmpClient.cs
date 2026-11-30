using System.Net;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Microsoft.Extensions.Options;

namespace NetMap.Agent.Snmp;

public sealed class SnmpClient(IOptions<AgentOptions> options) : ISnmpClient
{
    // Uma caminhada inteira (ex.: ifName de um switch de 48 portas) pode levar várias idas e voltas.
    private const int WalkTimeoutMultiplier = 5;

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
        var timeout = TimeSpan.FromMilliseconds(options.Value.SnmpTimeoutMs * WalkTimeoutMultiplier);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var list = new List<Variable>();
        try
        {
            await Messenger.WalkAsync(Version(target), ep, new OctetString(target.Settings.Community),
                    new ObjectIdentifier(rootOid), list, WalkMode.WithinSubtree, cts.Token)
                .WaitAsync(timeout, ct);
            return list.Where(v => !SnmpData.IsMissing(v.Data)).ToList();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new System.TimeoutException($"SNMP sem resposta de {target.Host}");
        }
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

using System.Net.NetworkInformation;

namespace NetMap.Agent.Checkers;

public sealed class IcmpChecker : IIcmpChecker
{
    public async Task<double?> PingAsync(string host, int timeoutMs, CancellationToken ct)
    {
        try
        {
            // Ping não é seguro para envios simultâneos: uma instância por checagem.
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(host, TimeSpan.FromMilliseconds(timeoutMs), null, null, ct);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // PingException (host inválido, sem rota...) conta como "não respondeu".
            return null;
        }
    }
}

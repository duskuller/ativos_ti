using System.Diagnostics;
using System.Net.Sockets;

namespace NetMap.Agent.Checkers;

public sealed class TcpChecker : ITcpChecker
{
    public async Task<double?> ConnectAsync(string host, int port, int timeoutMs, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            using var client = new TcpClient();
            var sw = Stopwatch.StartNew();
            await client.ConnectAsync(host, port, cts.Token);
            return Math.Round(sw.Elapsed.TotalMilliseconds, 1);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // Timeout, recusada, sem rota: a porta não está acessível.
            return null;
        }
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace NetMap.Agent.Checkers;

/// <summary>
/// Teste de porta TCP (só o "aperto de mão": nenhum dado é enviado).
/// <para>Fecha com RST (linger 0): sem isso, cada teste deixaria a porta local em TIME_WAIT por até 2–4 min e,
/// com centenas de equipamentos testados por TCP a cada 5 s, as portas efêmeras do servidor acabariam.
/// Também libera na hora a conexão em impressoras (porta 9100 costuma aceitar uma conexão por vez).</para>
/// <para>"Recusada" (RST) é diferente de "sem resposta": prova que o equipamento está ligado.</para>
/// </summary>
public sealed class TcpChecker(IHostResolver resolver) : ITcpChecker
{
    // Windows 10 1703+: falha o connect assim que chega um ICMP "inalcançável", em vez de esperar o timeout.
    private const SocketOptionName TcpFailConnectOnIcmpError = (SocketOptionName)18;

    public async Task<TcpReply> ConnectAsync(string host, int port, int timeoutMs, CancellationToken ct)
    {
        IPAddress address;
        try { address = await resolver.ResolveAsync(host, ct); }
        catch (HostNotFoundException ex) { return new TcpReply(TcpOutcome.Unreachable, null, ex.Message); }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        var sw = Stopwatch.StartNew();
        try
        {
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            socket.LingerState = new LingerOption(true, 0);
            socket.NoDelay = true;
            if (OperatingSystem.IsWindows())
            {
                try { socket.SetSocketOption(SocketOptionLevel.Tcp, TcpFailConnectOnIcmpError, true); }
                catch (SocketException) { /* Windows antigo: ignora */ }
            }
            await socket.ConnectAsync(new IPEndPoint(address, port), cts.Token);
            return new TcpReply(TcpOutcome.Open, Math.Round(sw.Elapsed.TotalMilliseconds, 1));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            // No Windows o "recusado" pode demorar ~1 s (o sistema repete o SYN após um RST): o tempo não é latência.
            return new TcpReply(TcpOutcome.Refused, Math.Round(sw.Elapsed.TotalMilliseconds, 1));
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.HostUnreachable or SocketError.HostDown)
        {
            return new TcpReply(TcpOutcome.Unreachable, null, "Destino inalcançável (o roteador da rede não encontra o equipamento)");
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.NetworkUnreachable)
        {
            return new TcpReply(TcpOutcome.Unreachable, null, "Sem rota até a rede do equipamento (VPN ou rota fora?)");
        }
        catch (Exception)
        {
            return new TcpReply(TcpOutcome.NoAnswer);
        }
    }
}

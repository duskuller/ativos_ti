using System.Net.NetworkInformation;

namespace NetMap.Agent.Checkers;

/// <summary>
/// Ping (ICMP echo) com <see cref="Ping"/> do .NET.
/// <para>Windows: usa IcmpSendEcho2 (assíncrono, sem prender threads; centenas de pings simultâneos são normais).</para>
/// <para>Linux/Docker: precisa de socket raw (root ou CAP_NET_RAW) ou de "ping sem privilégio"
/// (sysctl net.ipv4.ping_group_range); sem nenhum dos dois o .NET chama o programa <c>ping</c>
/// (um processo por teste — pesado). Ver docs/instalacao/03-instalar-agente.md.</para>
/// </summary>
public sealed class IcmpChecker(IHostResolver resolver) : IIcmpChecker
{
    public async Task<PingReply> PingAsync(string host, int timeoutMs, CancellationToken ct)
    {
        try
        {
            var address = await resolver.ResolveAsync(host, ct);
            // Ping não é seguro para envios simultâneos: uma instância por envio (descartada logo após).
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(address, TimeSpan.FromMilliseconds(timeoutMs), null, null, ct);
            return reply.Status == IPStatus.Success
                ? new PingReply(reply.RoundtripTime)
                : new PingReply(null, Describe(reply.Status));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (HostNotFoundException ex) { return new PingReply(null, ex.Message); }
        catch (PlatformNotSupportedException)
        {
            // Linux sem root/CAP_NET_RAW e sem o programa "ping" instalado.
            return new PingReply(null, NoPermission);
        }
        catch (PingException ex)
        {
            // Ex.: Linux sem permissão de ICMP e sem o programa "ping".
            return new PingReply(null, "Erro ao enviar ping: " + (ex.InnerException?.Message ?? ex.Message));
        }
        catch (Exception)
        {
            return PingReply.Timeout;
        }
    }

    public const string NoPermission =
        "Agente sem permissão para enviar ping (Linux: rode como root ou com CAP_NET_RAW)";

    /// <summary>Motivo específico quando um roteador respondeu com erro ICMP (melhor que só "sem resposta").</summary>
    public static string? Describe(IPStatus s) => s switch
    {
        IPStatus.DestinationHostUnreachable => "Destino inalcançável (o roteador da rede não encontra o equipamento)",
        IPStatus.DestinationNetworkUnreachable => "Sem rota até a rede do equipamento (VPN ou rota fora?)",
        IPStatus.TtlExpired or IPStatus.TimeExceeded or IPStatus.TtlReassemblyTimeExceeded => "Loop de roteamento (TTL expirado)",
        IPStatus.DestinationProhibited => "Ping bloqueado por firewall no caminho",
        IPStatus.PacketTooBig => "Pacote maior que o MTU do caminho",
        _ => null, // TimedOut e demais: "sem resposta" genérico
    };
}

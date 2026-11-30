using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace NetMap.Agent.Checkers;

/// <summary>Transforma o "IP" cadastrado (IP ou nome DNS) em endereço. Lança <see cref="HostNotFoundException"/> se o nome não existe.</summary>
public interface IHostResolver
{
    ValueTask<IPAddress> ResolveAsync(string host, CancellationToken ct);
}

public sealed class HostNotFoundException(string host, Exception? inner = null)
    : Exception($"Nome {host} não encontrado no DNS", inner)
{
    public string Host { get; } = host;
}

/// <summary>
/// Cache de DNS do agente. Sem ele, um equipamento cadastrado por nome gera uma consulta DNS a cada 5 s
/// (no Linux/Docker não há cache do sistema) e uma falha passageira do DNS derrubaria todos os
/// equipamentos cadastrados por nome. Guarda a resposta por <see cref="Ttl"/> e, se o DNS falhar,
/// continua usando a última resposta boa por até <see cref="StaleFor"/>.
/// Prefere IPv4 (VPN/MPLS de filial quase sempre é só IPv4); usa IPv6 se for o único endereço.
/// </summary>
public sealed class HostResolver(TimeProvider time) : IHostResolver
{
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan StaleFor = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, (IPAddress Address, DateTimeOffset At)> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Usado nos testes para simular o DNS.</summary>
    public Func<string, CancellationToken, Task<IPAddress[]>> Lookup { get; init; } = Dns.GetHostAddressesAsync;

    public async ValueTask<IPAddress> ResolveAsync(string host, CancellationToken ct)
    {
        host = host.Trim();
        if (IPAddress.TryParse(host, out var ip)) return ip;

        var now = time.GetUtcNow();
        if (_cache.TryGetValue(host, out var hit) && now - hit.At < Ttl) return hit.Address;

        try
        {
            var all = await Lookup(host, ct);
            var chosen = all.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                         ?? all.FirstOrDefault()
                         ?? throw new HostNotFoundException(host);
            _cache[host] = (chosen, now);
            return chosen;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            if (hit.Address is not null && now - hit.At < StaleFor) return hit.Address;
            throw ex as HostNotFoundException ?? new HostNotFoundException(host, ex);
        }
    }
}

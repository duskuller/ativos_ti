using Microsoft.Extensions.Options;
using NetMap.Shared;

namespace NetMap.Agent.Checkers;

/// <summary>Aplica o método configurado (Auto / Icmp / Tcp) e monta o motivo da falha.</summary>
public sealed class ReachabilityChecker(IIcmpChecker icmp, ITcpChecker tcp, IOptions<AgentOptions> options) : IReachabilityChecker
{
    public async Task<CheckResult> CheckAsync(AgentDevice d, CancellationToken ct)
    {
        var o = options.Value;
        switch (d.Method)
        {
            case CheckMethod.Icmp:
                return await PingOnly(d, o, ct);

            case CheckMethod.Tcp:
                var port = d.TcpPort ?? CategoryInfo.DefaultTcpPort(d.Category);
                if (port is null) return CheckResult.Fail("Porta TCP não configurada");
                var t = await tcp.ConnectAsync(d.Ip, port.Value, o.TcpTimeoutMs, ct);
                return t is { } ms ? CheckResult.Ok(ms) : CheckResult.Fail($"Sem resposta na porta {port}");

            default: // Auto: ping; se falhar e houver porta, tenta a porta.
                if (d.TcpPort is null) return await PingOnly(d, o, ct);
                var p = await icmp.PingAsync(d.Ip, o.PingTimeoutMs, ct);
                if (p is { } pms) return CheckResult.Ok(pms);
                var t2 = await tcp.ConnectAsync(d.Ip, d.TcpPort.Value, o.TcpTimeoutMs, ct);
                return t2 is { } tms ? CheckResult.Ok(tms) : CheckResult.Fail($"Sem resposta (ping e porta {d.TcpPort})");
        }
    }

    private async Task<CheckResult> PingOnly(AgentDevice d, AgentOptions o, CancellationToken ct)
    {
        var ms = await icmp.PingAsync(d.Ip, o.PingTimeoutMs, ct);
        return ms is { } v ? CheckResult.Ok(v) : CheckResult.Fail("Sem resposta ao ping");
    }
}

using Microsoft.Extensions.Options;
using NetMap.Shared;

namespace NetMap.Agent.Checkers;

/// <summary>
/// Aplica o método configurado (Auto / Icmp / Tcp) e monta o motivo da falha.
/// <para>
/// Ping com segunda tentativa: se o 1º ping não volta em <see cref="AgentOptions.PingRetryAfterMs"/>, um 2º é
/// enviado (o 1º continua valendo se chegar atrasado). Um pacote perdido isolado — comum em VPN, 4G e satélite —
/// não conta como falha; só a perda dos dois. Isso reduz muito o "cai e volta" falso: com 1 % de perda e
/// 1 ping por ciclo, 3 falhas seguidas aconteceriam dezenas de vezes por dia num parque de 1000 equipamentos.
/// Os pacotes perdidos continuam contando na perda (%) do link.
/// </para>
/// <para>
/// Porta TCP "recusada" (RST) = o equipamento está ligado e respondeu. No Auto (porta só como alternativa ao
/// ping bloqueado) isso conta como no ar. No método Tcp (a porta é o que se quer vigiar) conta como no ar com
/// aviso (amarelo: "porta fechada"). <see cref="AgentOptions.TcpRefusedMeansUp"/> = false desliga isso, para
/// redes onde um firewall no caminho responde RST no lugar do equipamento.
/// </para>
/// </summary>
public sealed class ReachabilityChecker(IIcmpChecker icmp, ITcpChecker tcp, IOptions<AgentOptions> options) : IReachabilityChecker
{
    public async Task<CheckResult> CheckAsync(AgentDevice d, CheckHint hint, CancellationToken ct)
    {
        var o = options.Value;
        var attempts = hint.AlreadyDown ? 1 : Math.Clamp(o.PingAttempts, 1, 3);
        switch (d.Method)
        {
            case CheckMethod.Icmp:
            {
                var (reply, lost) = await PingWithRetryAsync(d.Ip, attempts, o, ct);
                return reply.Ok ? CheckResult.Ok(reply.Ms, lost) : CheckResult.Fail(reply.Failure ?? "Sem resposta ao ping", lost);
            }

            case CheckMethod.Tcp:
            {
                var port = d.TcpPort ?? CategoryInfo.DefaultTcpPort(d.Category);
                if (port is null) return CheckResult.Fail("Porta TCP não configurada");
                TcpReply r = default;
                for (var i = 0; i < attempts; i++)
                {
                    r = await tcp.ConnectAsync(d.Ip, port.Value, o.TcpTimeoutMs, ct);
                    if (r.Outcome == TcpOutcome.Open) return CheckResult.Ok(r.Ms, i, viaTcp: true);
                    if (r.Outcome == TcpOutcome.Refused && o.TcpRefusedMeansUp)
                        return new CheckResult(true, null, null, i,
                            $"Porta {port} fechada (o equipamento responde, mas o serviço não)", ViaTcp: true);
                }
                return CheckResult.Fail(r.Failure ?? (r.Outcome == TcpOutcome.Refused
                    ? $"Porta {port} recusou a conexão"
                    : $"Sem resposta na porta {port}"), attempts - 1);
            }

            default: // Auto: ping; se falhar e houver porta, tenta a porta (ou o contrário, se o ping é bloqueado).
            {
                if (d.TcpPort is not { } tp)
                {
                    var (only, lostOnly) = await PingWithRetryAsync(d.Ip, attempts, o, ct);
                    return only.Ok ? CheckResult.Ok(only.Ms, lostOnly) : CheckResult.Fail(only.Failure ?? "Sem resposta ao ping", lostOnly);
                }

                if (hint.PreferTcp && await TcpAliveAsync(d.Ip, tp, o, ct) is { } first) return first;

                var (p, lost) = await PingWithRetryAsync(d.Ip, attempts, o, ct);
                if (p.Ok) return CheckResult.Ok(p.Ms, lost);
                if (!hint.PreferTcp && await TcpAliveAsync(d.Ip, tp, o, ct) is { } viaTcp) return viaTcp;
                // Ping perdido não entra na perda (%) quando o ping é bloqueado de propósito: só a falha total conta.
                return CheckResult.Fail(p.Failure ?? $"Sem resposta (ping e porta {tp})");
            }
        }
    }

    private async Task<CheckResult?> TcpAliveAsync(string ip, int port, AgentOptions o, CancellationToken ct)
    {
        var t = await tcp.ConnectAsync(ip, port, o.TcpTimeoutMs, ct);
        return t.Outcome switch
        {
            TcpOutcome.Open => CheckResult.Ok(t.Ms, viaTcp: true),
            TcpOutcome.Refused when o.TcpRefusedMeansUp => CheckResult.Ok(null, viaTcp: true),
            _ => null,
        };
    }

    /// <summary>
    /// Até <paramref name="attempts"/> pings; o próximo sai quando o anterior falhou ou demorou mais que
    /// <see cref="AgentOptions.PingRetryAfterMs"/>. Devolve a primeira resposta boa e quantos pings foram perdidos.
    /// Tempo máximo: (attempts-1) × PingRetryAfterMs + PingTimeoutMs.
    /// </summary>
    private async Task<(PingReply Reply, int Lost)> PingWithRetryAsync(string host, int attempts, AgentOptions o, CancellationToken ct)
    {
        if (attempts <= 1)
        {
            var single = await icmp.PingAsync(host, o.PingTimeoutMs, ct);
            return (single, single.Ok ? 0 : 1);
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = new List<(Task<PingReply> Task, int Index)>();
        var started = 0;
        var failed = 0;
        string? specific = null;
        try
        {
            while (true)
            {
                if (started < attempts) pending.Add((icmp.PingAsync(host, o.PingTimeoutMs, cts.Token), started++));
                if (pending.Count == 0) return (new PingReply(null, specific), failed);

                // Espera alguma resposta ou a hora de mandar o próximo ping.
                using var retryCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                var retryAt = started < attempts
                    ? Task.Delay(Math.Max(1, o.PingRetryAfterMs), retryCts.Token)
                    : null;
                while (pending.Count > 0)
                {
                    var waitOn = pending.Select(p => (Task)p.Task).ToList();
                    if (retryAt is not null) waitOn.Add(retryAt);
                    var done = await Task.WhenAny(waitOn);
                    if (done == retryAt) break; // demorou: manda o próximo, mantendo os anteriores pendentes

                    var item = pending.First(p => p.Task == done);
                    pending.Remove(item);
                    var r = await item.Task;
                    if (r.Ok)
                    {
                        // Perdidos = os que já falharam + os enviados antes deste que ainda não voltaram.
                        return (r, failed + pending.Count(p => p.Index < item.Index));
                    }
                    failed++;
                    specific ??= r.Failure;
                    if (pending.Count == 0) break; // falhou rápido (ex.: inalcançável): tenta de novo já
                }
                retryCts.Cancel();
                if (retryAt is not null) await retryAt.ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
        finally
        {
            cts.Cancel(); // pings ainda pendentes (atrasados) são abandonados
        }
    }
}

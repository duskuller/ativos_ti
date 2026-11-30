using NetMap.Shared;

namespace NetMap.Agent.Checkers;

/// <summary>Resposta de um ping. <see cref="Failure"/> traz um motivo específico (sem rota, inalcançável...) ou null = só "sem resposta".</summary>
public readonly record struct PingReply(double? Ms, string? Failure = null)
{
    public bool Ok => Ms is not null;
    public static PingReply Timeout => new(null);
}

public interface IIcmpChecker
{
    Task<PingReply> PingAsync(string host, int timeoutMs, CancellationToken ct);
}

public enum TcpOutcome
{
    /// <summary>Porta aberta (conexão completa).</summary>
    Open,
    /// <summary>O equipamento respondeu "porta fechada" (RST): ele está ligado, mas o serviço não.</summary>
    Refused,
    /// <summary>Nada respondeu dentro do tempo (desligado, cabo, firewall descartando).</summary>
    NoAnswer,
    /// <summary>Roteador avisou que não há caminho até o equipamento.</summary>
    Unreachable,
}

public readonly record struct TcpReply(TcpOutcome Outcome, double? Ms = null, string? Failure = null);

public interface ITcpChecker
{
    Task<TcpReply> ConnectAsync(string host, int port, int timeoutMs, CancellationToken ct);
}

public interface IReachabilityChecker
{
    Task<CheckResult> CheckAsync(AgentDevice device, CheckHint hint, CancellationToken ct);
}

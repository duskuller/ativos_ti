namespace NetMap.Agent.Checkers;

public interface IIcmpChecker
{
    /// <summary>Latência em ms, ou null se não respondeu.</summary>
    Task<double?> PingAsync(string host, int timeoutMs, CancellationToken ct);
}

public interface ITcpChecker
{
    /// <summary>Tempo de conexão em ms, ou null se a porta não aceitou a conexão.</summary>
    Task<double?> ConnectAsync(string host, int port, int timeoutMs, CancellationToken ct);
}

public interface IReachabilityChecker
{
    Task<CheckResult> CheckAsync(NetMap.Shared.AgentDevice device, CancellationToken ct);
}

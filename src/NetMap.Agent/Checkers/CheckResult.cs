namespace NetMap.Agent.Checkers;

/// <summary>Resultado de uma checagem de alcance. <see cref="FailureReason"/> só quando falhou.</summary>
public sealed record CheckResult(bool Success, double? LatencyMs, string? FailureReason)
{
    public static CheckResult Ok(double latencyMs) => new(true, latencyMs, null);
    public static CheckResult Fail(string reason) => new(false, null, reason);
}

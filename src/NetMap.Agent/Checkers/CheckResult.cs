namespace NetMap.Agent.Checkers;

/// <summary>
/// Resultado de uma checagem de alcance. <see cref="FailureReason"/> só quando falhou.
/// <para><see cref="LatencyMs"/> pode ser null num sucesso (ex.: porta recusada, cujo tempo não representa a latência).</para>
/// <para><see cref="LostProbes"/>: pacotes perdidos nesta checagem (ex.: 1º ping perdido e 2º respondeu) — entram na perda do link.</para>
/// <para><see cref="Warning"/>: equipamento responde, mas com problema (ex.: porta TCP fechada) ⇒ amarelo.</para>
/// <para><see cref="ViaTcp"/>: quem respondeu foi a porta TCP (no método Auto, o agente passa a testar a porta primeiro).</para>
/// </summary>
public sealed record CheckResult(bool Success, double? LatencyMs, string? FailureReason,
    int LostProbes = 0, string? Warning = null, bool ViaTcp = false)
{
    public static CheckResult Ok(double? latencyMs, int lostProbes = 0, bool viaTcp = false) =>
        new(true, latencyMs, null, lostProbes, null, viaTcp);

    public static CheckResult Fail(string reason, int lostProbes = 0) => new(false, null, reason, lostProbes);
}

/// <summary>
/// O que o agente já sabe do equipamento e muda a forma de testar.
/// <para><see cref="AlreadyDown"/>: já está fora — basta uma tentativa (economiza tempo e vagas de paralelismo).</para>
/// <para><see cref="PreferTcp"/>: no método Auto, a última resposta veio da porta TCP (ping bloqueado) — testa a porta primeiro.</para>
/// </summary>
public readonly record struct CheckHint(bool AlreadyDown = false, bool PreferTcp = false);

namespace NetMap.Shared;

/// <summary>
/// Janela de manutenção programada (filial inteira ou um equipamento): enquanto ativa, quedas não geram aviso nem
/// incidente de SLA. Regras puras (validação e "está ativa agora?").
/// </summary>
public static class MaintenanceRules
{
    /// <summary>Duração máxima de uma janela (evita "manutenção eterna" que silencia a filial para sempre).</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(31);
    public const int MaxReasonLength = 200;

    /// <summary>Ativa de <paramref name="start"/> (incluso) até <paramref name="end"/> (excluso).</summary>
    public static bool IsActive(DateTimeOffset start, DateTimeOffset end, DateTimeOffset now) => start <= now && now < end;

    /// <summary>Mensagem de erro (pt-BR) ou null se a janela é válida.</summary>
    public static string? Validate(DateTimeOffset start, DateTimeOffset end, string? reason, DateTimeOffset now)
    {
        if (end <= start) return "O fim da manutenção precisa ser depois do início.";
        if (end <= now) return "Esse período já terminou.";
        if (end - start > MaxDuration) return "A manutenção pode durar no máximo 31 dias.";
        if (string.IsNullOrWhiteSpace(reason)) return "Informe o motivo da manutenção.";
        if (reason.Trim().Length > MaxReasonLength) return "Motivo muito longo (até 200 caracteres).";
        return null;
    }
}

/// <summary>Vencimento de garantia de equipamento e de licença: avisos com 60, 30 e 7 dias e no dia (ou já vencida).</summary>
public static class ExpiryRules
{
    /// <summary>Marcos de aviso, em dias antes do vencimento (0 = vence hoje ou já venceu).</summary>
    public static readonly int[] Stages = [60, 30, 7, 0];

    public static int DaysLeft(DateOnly until, DateOnly today) => until.DayNumber - today.DayNumber;

    /// <summary>Menor marco já alcançado (ex.: faltam 20 dias → 30), ou null se faltam mais de 60 dias.</summary>
    public static int? Stage(int daysLeft) => daysLeft > Stages[0] ? null : Stages.Where(s => daysLeft <= s).Min();

    /// <summary>Avisa ao entrar num marco ainda não avisado (cada marco avisa uma vez; pular marcos avisa só o atual).</summary>
    public static bool ShouldAlert(int? stage, int? alreadyAlerted) => stage is { } s && (alreadyAlerted is null || s < alreadyAlerted);

    /// <summary>Texto curto: "vence em 30 dias", "vence amanhã", "vence hoje", "vencida há 3 dias".</summary>
    public static string Describe(int daysLeft) => daysLeft switch
    {
        < -1 => $"vencida há {-daysLeft} dias",
        -1 => "vencida há 1 dia",
        0 => "vence hoje",
        1 => "vence amanhã",
        _ => $"vence em {daysLeft} dias",
    };
}

using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>Regras para nomes de filial (renomear) e de grupos.</summary>
public static class SiteNames
{
    /// <summary>Nome da filial (ex.: "CENTRO DE DISTRIBUIÇÃO 30 - SIMÕES FILHO").</summary>
    public const int MaxLength = 60;

    /// <summary>Nomes de grupos da empresa e de tipos renomeados (aparecem em blocos pequenos na TV).</summary>
    public const int GroupMaxLength = 40;

    public static string Clean(string? name) => string.Join(' ', (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Compara sem diferenciar maiúsculas e acentos ("São Luís" = "sao luis").</summary>
    public static string Normalize(string name)
    {
        var d = Clean(name).Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString().ToLowerInvariant();
    }

    public static string? Validate(string? name, IEnumerable<string> otherNames, string what = "filial")
    {
        var n = Clean(name);
        var max = what == "filial" ? MaxLength : GroupMaxLength;
        if (n.Length == 0) return "Informe um nome";
        if (n.Length > max) return $"Use no máximo {max} caracteres";
        var key = Normalize(n);
        if (otherNames.Any(o => Normalize(o) == key)) return $"Já existe {(what == "filial" ? "uma filial" : "um grupo")} com esse nome";
        return null;
    }
}

/// <summary>Renomear um tipo padrão em "O que monitorar".</summary>
public static class CategoryLabels
{
    /// <summary>
    /// Valida o nome novo de um tipo. Vazio ou igual ao nome padrão = volta ao padrão (Label null).
    /// Não pode repetir o nome de outro tipo (já renomeado ou padrão) nem de um grupo da empresa.
    /// </summary>
    public static (string? Label, string? Error) Normalize(DeviceCategory category, string? input, IEnumerable<string> otherNames)
    {
        var n = SiteNames.Clean(input);
        if (n.Length == 0 || SiteNames.Normalize(n) == SiteNames.Normalize(CategoryInfo.Label(category))) return (null, null);
        if (n.Length > SiteNames.GroupMaxLength) return (null, $"Use no máximo {SiteNames.GroupMaxLength} caracteres");
        var key = SiteNames.Normalize(n);
        if (otherNames.Any(o => SiteNames.Normalize(o) == key)) return (null, "Já existe um tipo ou grupo com esse nome");
        return (n, null);
    }
}

public static class GroupNames
{
    public static string? Validate(string? name, IEnumerable<string> otherNames) => SiteNames.Validate(name, otherNames, "grupo");
}

public sealed record ProviderInput(string Name, string? SupportPhone, string? SupportEmail, string? ContractNumber,
    double? ContractRepairHours, string? Notes);

/// <summary>Regras do cadastro de operadoras e dos campos de link do equipamento.</summary>
public static class ProviderRules
{
    public const int MaxName = 60, MaxPhone = 40, MaxEmail = 120, MaxContract = 60, MaxNotes = 500, MaxCircuit = 60;
    public const double MinRepairHours = 0.25, MaxRepairHours = 720;
    public const int MinBandwidth = 1, MaxBandwidth = 100000;

    public const string DuplicateName = "Já existe uma operadora com esse nome";

    /// <param name="currentName">
    /// Nome atual (edição). Se o nome não mudou, não verifica repetição: a migração pode ter criado nomes quase iguais
    /// ("Telefônica" e "Telefonica") e a TI precisa conseguir editar os outros campos.
    /// </param>
    public static string? Validate(ProviderInput input, IEnumerable<string> otherNames, string? currentName = null)
    {
        var n = SiteNames.Clean(input.Name);
        if (n.Length == 0) return "Informe um nome";
        if (n.Length > MaxName) return $"Use no máximo {MaxName} caracteres";
        var key = SiteNames.Normalize(n);
        if ((currentName is null || n != SiteNames.Clean(currentName)) && otherNames.Any(o => SiteNames.Normalize(o) == key)) return DuplicateName;
        if (Trim(input.SupportPhone)?.Length > MaxPhone) return $"Telefone: use no máximo {MaxPhone} caracteres";
        if (Trim(input.SupportEmail) is { } e && (e.Length > MaxEmail || !ValidEmail(e))) return "E-mail do suporte inválido";
        if (Trim(input.ContractNumber)?.Length > MaxContract) return $"Contrato: use no máximo {MaxContract} caracteres";
        if (input.ContractRepairHours is { } h && !(h >= MinRepairHours && h <= MaxRepairHours))
            return "Prazo do contrato entre 0,25 e 720 horas";
        if (Trim(input.Notes)?.Length > MaxNotes) return $"Observações: use no máximo {MaxNotes} caracteres";
        return null;
    }

    public static string? ValidateLinkFields(string? circuitId, int? bandwidthMbps)
    {
        if (Trim(circuitId)?.Length > MaxCircuit) return $"Circuito: use no máximo {MaxCircuit} caracteres";
        if (bandwidthMbps is { } b && (b < MinBandwidth || b > MaxBandwidth)) return "Velocidade entre 1 e 100000 Mb";
        return null;
    }

    /// <summary>Violação de índice único no PostgreSQL (23505): outro pedido gravou o mesmo nome ao mesmo tempo.</summary>
    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation };

    public static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static bool ValidEmail(string e) =>
        e.Contains('@') && !e.Contains(' ') && MimeKit.MailboxAddress.TryParse(e, out var m) && m.Address.Contains('.', StringComparison.Ordinal);

    /// <summary>A operadora existe na empresa do contexto (o filtro global esconde as de outras empresas).</summary>
    public static Task<bool> BelongsAsync(AppDb db, Guid id) => db.LinkProviders.AnyAsync(p => p.Id == id);

    /// <summary>Exclui a operadora da empresa; os links ficam sem operadora (FK SetNull). Incidentes (id congelado, sem FK) não mudam.</summary>
    public static async Task<int> DeleteAsync(AppDb db, Guid id)
    {
        await db.Devices.Where(d => d.LinkProviderId == id).ExecuteUpdateAsync(x => x.SetProperty(d => d.LinkProviderId, (Guid?)null));
        return await db.LinkProviders.Where(p => p.Id == id).ExecuteDeleteAsync();
    }
}

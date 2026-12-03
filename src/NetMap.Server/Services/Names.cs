using System.Globalization;
using System.Text;

namespace NetMap.Server.Services;

/// <summary>Regras para nomes de filial (renomear) e de grupos.</summary>
public static class SiteNames
{
    public const int MaxLength = 40;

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
        if (n.Length == 0) return "Informe um nome";
        if (n.Length > MaxLength) return $"Use no máximo {MaxLength} caracteres";
        var key = Normalize(n);
        if (otherNames.Any(o => Normalize(o) == key)) return $"Já existe {(what == "filial" ? "uma filial" : "um grupo")} com esse nome";
        return null;
    }
}

public static class GroupNames
{
    public static string? Validate(string? name, IEnumerable<string> otherNames) => SiteNames.Validate(name, otherNames, "grupo");
}

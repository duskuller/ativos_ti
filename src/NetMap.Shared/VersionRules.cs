using System.Reflection;

namespace NetMap.Shared;

/// <summary>Comparação de versões "1.2.3" (ignora sufixos como "+hash" ou "-beta").</summary>
public static class VersionRules
{
    /// <summary>Versão do assembly informado, sem o sufixo "+hash".</summary>
    public static string Of(Assembly asm)
    {
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "0.0.0";
        var plus = v.IndexOf('+');
        return plus > 0 ? v[..plus] : v;
    }

    /// <summary>Lê até 3 números ("1.10.2"); falha = null.</summary>
    public static (int, int, int)? Parse(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var core = v.Trim().Split('+', '-')[0];
        var parts = core.Split('.');
        if (parts.Length == 0) return null;
        var n = new int[3];
        for (var i = 0; i < 3 && i < parts.Length; i++)
            if (!int.TryParse(parts[i], out n[i]) || n[i] < 0) return null;
        return (n[0], n[1], n[2]);
    }

    /// <summary>O agente está numa versão mais antiga que a do servidor? Versão desconhecida = não.</summary>
    public static bool IsOutdated(string? agentVersion, string serverVersion)
    {
        var a = Parse(agentVersion); var s = Parse(serverVersion);
        return a is not null && s is not null && a.Value.CompareTo(s.Value) < 0;
    }
}

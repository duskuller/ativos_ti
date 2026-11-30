using System.Reflection;

namespace NetMap.Agent;

public static class AgentVersion
{
    /// <summary>Versão informacional do assembly, sem o sufixo "+hash" do commit.</summary>
    public static string Current { get; } = Read();

    private static string Read()
    {
        var v = typeof(AgentVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? typeof(AgentVersion).Assembly.GetName().Version?.ToString()
                ?? "0.0.0";
        var plus = v.IndexOf('+');
        return plus > 0 ? v[..plus] : v;
    }
}

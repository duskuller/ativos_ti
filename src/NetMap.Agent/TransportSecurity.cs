using System.Net;

namespace NetMap.Agent;

/// <summary>Aviso na partida quando a chave do agente vai sem criptografia (ServerUrl http:// fora desta máquina).</summary>
public static class TransportSecurity
{
    /// <summary>true se a URL é http:// para outro computador (a chave X-Agent-Key e os dados vão abertos na rede).</summary>
    public static bool IsInsecure(string? serverUrl)
    {
        if (!Uri.TryCreate(serverUrl?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp) return false;
        if (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)) return false;
        return !(IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
    }

    /// <summary>Problema na configuração (endereço/chave vazios ou ainda os de exemplo), ou null se parece certa.</summary>
    public static string? ConfigProblem(AgentOptions o)
    {
        var url = o.ServerUrl?.Trim() ?? "";
        var key = o.Key?.Trim() ?? "";
        if (url.Length == 0 || url.Contains("ativosti.empresa.local", StringComparison.OrdinalIgnoreCase))
            return "Agent:ServerUrl não configurado (vazio ou o endereço de exemplo).";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
            return $"Agent:ServerUrl inválido: \"{url}\" (use http://... ou https://...).";
        if (key.Length == 0) return "Agent:Key não configurada.";
        if (key.StartsWith('\'') || key.StartsWith('"') || key.EndsWith('\'') || key.EndsWith('"') || key.Contains(' '))
            return "Agent:Key tem aspas ou espaços: deixe só nmk_... .";
        return null;
    }

    public static void WarnIfInsecure(AgentOptions options, ILogger log)
    {
        if (ConfigProblem(options) is { } problem)
            log.LogError("{Problem} Rode o install-agent.ps1 (da pasta do zip) ou corrija C:\\AtivosTI\\agent\\appsettings.Production.json " +
                         "e reinicie o serviço \"Ativos TI - Agente\".", problem);
        if (IsInsecure(options.ServerUrl))
            log.LogWarning("Agent:ServerUrl usa http:// ({Url}): a chave do agente trafega sem criptografia na rede. " +
                           "Ative HTTPS no servidor e use https:// (veja o guia de instalação do agente).", options.ServerUrl);
    }
}

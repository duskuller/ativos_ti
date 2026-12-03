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

    public static void WarnIfInsecure(AgentOptions options, ILogger log)
    {
        if (IsInsecure(options.ServerUrl))
            log.LogWarning("Agent:ServerUrl usa http:// ({Url}): a chave do agente trafega sem criptografia na rede. " +
                           "Ative HTTPS no servidor e use https:// (veja o guia de instalação do agente).", options.ServerUrl);
    }
}

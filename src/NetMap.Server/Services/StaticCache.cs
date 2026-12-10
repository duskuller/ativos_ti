namespace NetMap.Server.Services;

/// <summary>
/// Cache do frontend no navegador. Sem isto o navegador pode continuar usando a tela de uma versão antiga depois da
/// atualização do servidor (index.html guardado apontando para os arquivos antigos).
/// </summary>
public static class StaticCache
{
    public const string NoCache = "no-cache";
    public const string Immutable = "public, max-age=31536000, immutable";
    public const string OneHour = "public, max-age=3600";

    /// <summary>index.html e rotas do React: sempre conferir; /assets/* (nome com hash): guardar; resto: 1 hora.</summary>
    public static string CacheControlFor(string path)
    {
        if (path.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase)) return Immutable;
        var name = path[(path.LastIndexOf('/') + 1)..];
        if (name.Length == 0 || name.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || !name.Contains('.')) return NoCache;
        return OneHour;
    }
}

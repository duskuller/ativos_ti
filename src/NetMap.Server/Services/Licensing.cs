using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting.Server;

namespace NetMap.Server.Services;

// Licenciamento (opção simples): só vale quando o sistema roda no IIS da empresa.
// Fora do IIS (VPS/Docker, dotnet run, quem baixa do GitHub) nada é exigido.
// A licença é um arquivo "licenca.key" na pasta do servidor, assinado pela chave secreta do dono.
// Detalhes do desenho: entregue à parte (não versionado).

/// <summary>Chave PÚBLICA do dono (confere a assinatura das licenças). Pode ser pública; fica embutida de propósito.</summary>
internal static class LicensePublicKey
{
    public const string Base64 =
        "MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAueFZGCcNIOjarygFSGhYVIZV9Hszh6gODAa+0js2wLig0PFy5d5qIUXJPeIMnKwS070L36szaENNv1HLg6UFRQkWdQu8rSIOBcoQ6Fe+sk6EdX8+TQa0zk1tuwp13vrkF73u3onguq4MU4x86hNQ7z3I8/U5jne9FHh3jniKN4Xd54WoecZ1jrkoahlCLlRBVn9Vs/5eMlDJmokhKOAzL4DK5Q9vtP0lwF59u+V0TP/PXkqNakdlpyTx/eMcVI54u533t91zuA9FZig5gySzuWkD1Bb+t9v8tnhZLv/whAJsQ3RO7qK9/dDURIJzL02d/yggJcjU4r+AR3bUB7hj/QIDAQAB";
}

/// <summary>Formato e verificação da licença (puro, testável). Igual à ferramenta geradora do dono.</summary>
internal static class LicenseFormat
{
    private const string Prefixo = "AT1";

    /// <summary>Confere a assinatura e lê o vencimento. false = texto ausente/inválido/adulterado.</summary>
    public static bool TryRead(string? texto, RSA chavePublica, out DateTime vencimentoUtc)
    {
        vencimentoUtc = default;
        if (string.IsNullOrWhiteSpace(texto)) return false;
        var partes = texto.Trim().Split('.');
        if (partes.Length != 2) return false;
        byte[] bytes, assinatura;
        try { bytes = B64UrlDec(partes[0]); assinatura = B64UrlDec(partes[1]); }
        catch { return false; }

        if (!chavePublica.VerifyData(bytes, assinatura, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            return false;

        var campos = Encoding.UTF8.GetString(bytes).Split('|');
        if (campos.Length != 2 || campos[0] != Prefixo) return false;
        if (!DateTime.TryParseExact(campos[1], "yyyy-MM-dd", null,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out var venc))
            return false;
        vencimentoUtc = venc.Date;
        return true;
    }

    /// <summary>Decide se o sistema deve ficar travado, a partir do conteúdo do arquivo de licença.</summary>
    public static (bool Locked, string Reason) Evaluate(string? fileContent, RSA chavePublica, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(fileContent)) return (true, "sem licença");
        if (!TryRead(fileContent, chavePublica, out var venc)) return (true, "licença inválida");
        if (utcNow.Date > venc) return (true, $"licença vencida em {venc:yyyy-MM-dd}");
        return (false, $"licença válida até {venc:yyyy-MM-dd}");
    }

    private static byte[] B64UrlDec(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        s += (s.Length % 4) switch { 2 => "==", 3 => "=", _ => "" };
        return Convert.FromBase64String(s);
    }
}

/// <summary>
/// Estado da licença no servidor: só exige quando hospedado no IIS. Relê o arquivo de tempos em tempos,
/// então trocar o licenca.key destrava sem reiniciar.
/// </summary>
public sealed class LicenseState
{
    private static readonly TimeSpan Recheck = TimeSpan.FromSeconds(60);
    private readonly string _licensePath;
    private readonly RSA _publicKey;
    private readonly ILogger<LicenseState> _log;
    private readonly object _gate = new();
    private DateTimeOffset _checkedAt = DateTimeOffset.MinValue;
    private bool _locked;
    private string _reason = "";
    private bool _lastLoggedLocked;

    /// <summary>true = rodando no IIS da empresa (onde a licença é exigida).</summary>
    public bool Enforced { get; }

    public LicenseState(IHostEnvironment env, IServer server, ILogger<LicenseState> log)
    {
        _log = log;
        _licensePath = Path.Combine(env.ContentRootPath, "licenca.key");
        _publicKey = RSA.Create();
        _publicKey.ImportSubjectPublicKeyInfo(Convert.FromBase64String(LicensePublicKey.Base64), out _);
        Enforced = IsHostedInIis(server);
    }

    // Para testes: injeta a chave pública e o caminho, sem exigir IIS pela hospedagem.
    internal LicenseState(string licensePath, RSA publicKey, bool enforced, ILogger<LicenseState> log)
    {
        _log = log;
        _licensePath = licensePath;
        _publicKey = publicKey;
        Enforced = enforced;
    }

    /// <summary>O sistema deve ficar travado agora? (sempre false fora do IIS).</summary>
    public bool IsLocked()
    {
        if (!Enforced) return false;
        lock (_gate)
        {
            if (DateTimeOffset.UtcNow - _checkedAt >= Recheck)
            {
                string? content = null;
                try { if (File.Exists(_licensePath)) content = File.ReadAllText(_licensePath); }
                catch (Exception ex) { _log.LogWarning(ex, "Não consegui ler o arquivo de licença."); }
                (_locked, _reason) = LicenseFormat.Evaluate(content, _publicKey, DateTime.UtcNow);
                _checkedAt = DateTimeOffset.UtcNow;
                if (_locked != _lastLoggedLocked)
                {
                    if (_locked) _log.LogWarning("Sistema em modo de atualização ({Reason}).", _reason);
                    else _log.LogInformation("Licença reconhecida ({Reason}).", _reason);
                    _lastLoggedLocked = _locked;
                }
            }
            return _locked;
        }
    }

    private static bool IsHostedInIis(IServer server)
    {
        // O IIS (in-process e atrás do ANCM) define APP_POOL_ID; Docker/Kestrel/dev não.
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APP_POOL_ID"))) return true;
        return server.GetType().FullName?.Contains("IIS", StringComparison.OrdinalIgnoreCase) == true;
    }
}

/// <summary>Quando travado (só no IIS), mostra a página "Sistema em atualização" e bloqueia o resto.</summary>
public sealed class LicenseGuardMiddleware(RequestDelegate next, LicenseState state)
{
    private static readonly string Page = LoadPage();

    public async Task Invoke(HttpContext ctx)
    {
        if (!state.IsLocked()) { await next(ctx); return; }

        var path = ctx.Request.Path;
        if (path.Equals("/healthz", StringComparison.OrdinalIgnoreCase)) { await next(ctx); return; } // infra continua vendo o processo de pé

        ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        ctx.Response.Headers.RetryAfter = "120";
        ctx.Response.Headers.CacheControl = "no-store";

        if (path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs"))
        {
            await ctx.Response.WriteAsJsonAsync(new { error = "Sistema em atualização." });
            return;
        }
        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.WriteAsync(Page);
    }

    private static string LoadPage()
    {
        var asm = typeof(LicenseGuardMiddleware).Assembly;
        var name = Array.Find(asm.GetManifestResourceNames(), n => n.EndsWith("atualizacao.html", StringComparison.OrdinalIgnoreCase));
        if (name is null) return "<!doctype html><title>Sistema em atualização</title><h1>Sistema em atualização</h1>";
        using var s = asm.GetManifestResourceStream(name)!;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}

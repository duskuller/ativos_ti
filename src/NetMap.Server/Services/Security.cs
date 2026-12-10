using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

/// <summary>
/// Opções de segurança (seção "Security" do appsettings).
/// </summary>
public sealed class SecurityOptions
{
    /// <summary>
    /// true (padrão, instalação na empresa): o servidor pode chamar endereços da rede interna
    /// (ex.: Zabbix em 10.x). No SaaS use false: bloqueia rede privada, loopback e link-local.
    /// Endereços de metadados de nuvem (169.254.169.254 etc.) são sempre bloqueados.
    /// </summary>
    public bool AllowPrivateOutbound { get; set; } = true;

    /// <summary>
    /// Domínios aceitos para o webhook do Teams (Workflows), separados por vírgula.
    /// Vazio = qualquer endereço https.
    /// </summary>
    public string TeamsAllowedHosts { get; set; } = "logic.azure.com,logic.azure.us,powerplatform.com";

    /// <summary>Proxies confiáveis para X-Forwarded-For/Proto (IPs ou CIDRs, vírgula). "*" = qualquer um.</summary>
    public string TrustedProxies { get; set; } = "";

    /// <summary>Envia Strict-Transport-Security quando a requisição chega por HTTPS (fora de Development).</summary>
    public bool Hsts { get; set; } = true;

    /// <summary>Substitui a Content-Security-Policy padrão (vazio = padrão; "off" = não envia).</summary>
    public string ContentSecurityPolicy { get; set; } = "";

    /// <summary>
    /// Opcional (Windows): impressão digital de um certificado em "Computador Local\Pessoal" (LocalMachine\My) usado para
    /// criptografar as chaves do Data Protection guardadas no banco. Sem isso, quem tem um backup do banco consegue
    /// abrir os segredos (senha do SMTP, tokens do Telegram).
    /// </summary>
    public string KeyProtectionCertificateThumbprint { get; set; } = "";
    /// <summary>Opcional (Linux/Docker): arquivo .pfx com o certificado para proteger as chaves (alternativa ao thumbprint).</summary>
    public string KeyProtectionCertificatePath { get; set; } = "";
    /// <summary>Senha do .pfx de <see cref="KeyProtectionCertificatePath"/>.</summary>
    public string KeyProtectionCertificatePassword { get; set; } = "";
}

/// <summary>Certificado que protege as chaves do Data Protection (Security:KeyProtectionCertificate*).</summary>
public static class KeyProtection
{
    /// <summary>
    /// Carrega o certificado configurado; null se nada foi configurado. Configurado mas inválido = erro na partida
    /// (melhor parar do que gravar chaves novas sem proteção achando que estão protegidas).
    /// </summary>
    public static System.Security.Cryptography.X509Certificates.X509Certificate2? Load(SecurityOptions o)
    {
        var thumb = new string((o.KeyProtectionCertificateThumbprint ?? "").Where(char.IsAsciiHexDigit).ToArray());
        if (thumb.Length > 0)
        {
            using var store = new System.Security.Cryptography.X509Certificates.X509Store(
                System.Security.Cryptography.X509Certificates.StoreName.My,
                System.Security.Cryptography.X509Certificates.StoreLocation.LocalMachine);
            store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
            var found = store.Certificates.Find(System.Security.Cryptography.X509Certificates.X509FindType.FindByThumbprint, thumb, false);
            var cert = found.Count > 0 ? found[0] : throw new InvalidOperationException(
                $"Security:KeyProtectionCertificateThumbprint: certificado {thumb} não encontrado em LocalMachine\\My.");
            return cert.HasPrivateKey ? cert : throw new InvalidOperationException(
                $"Security:KeyProtectionCertificateThumbprint: o certificado {thumb} não tem chave privada (ou o pool do IIS não pode lê-la).");
        }
        if (!string.IsNullOrWhiteSpace(o.KeyProtectionCertificatePath))
        {
            var flags = OperatingSystem.IsWindows()
                ? System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.MachineKeySet
                : System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.EphemeralKeySet;
            var cert = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(
                o.KeyProtectionCertificatePath.Trim(), string.IsNullOrEmpty(o.KeyProtectionCertificatePassword) ? null : o.KeyProtectionCertificatePassword,
                flags);
            return cert.HasPrivateKey ? cert : throw new InvalidOperationException(
                "Security:KeyProtectionCertificatePath: o arquivo .pfx não tem chave privada.");
        }
        return null;
    }
}

/// <summary>Proteção contra SSRF: decide quais destinos o servidor pode chamar (Zabbix, Teams).</summary>
public static class OutboundGuard
{
    private static readonly IPAddress[] Metadata =
    [
        IPAddress.Parse("169.254.169.254"), // AWS/Azure/GCP/DigitalOcean/Hetzner...
        IPAddress.Parse("169.254.170.2"),   // AWS ECS
        IPAddress.Parse("100.100.100.200"), // Alibaba
        IPAddress.Parse("fd00:ec2::254"),   // AWS IPv6
    ];

    public static bool IsBlocked(IPAddress ip, bool allowPrivate)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (Metadata.Any(m => m.Equals(ip))) return true;
        if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return true;
        if (allowPrivate) return false;

        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] switch
            {
                0 or 10 or 127 => true,
                100 => b[1] is >= 64 and <= 127,          // CGNAT 100.64/10
                169 => b[1] == 254,                        // link-local
                172 => b[1] is >= 16 and <= 31,
                192 => (b[1] == 168) || (b[1] == 0 && b[2] is 0 or 2), // 192.168/16, 192.0.0/24, 192.0.2/24
                198 => b[1] is 18 or 19 || (b[1] == 51 && b[2] == 100),
                203 => b[1] == 0 && b[2] == 113,
                >= 224 => true,                            // multicast, reservado, broadcast
                _ => false,
            };
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal) return true;
            var b = ip.GetAddressBytes();
            // NAT64 (64:ff9b::/96) e 6to4 (2002::/16) carregam um IPv4 embutido.
            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b)
                return IsBlocked(new IPAddress(b[12..16]), false);
            if (b[0] == 0x20 && b[1] == 0x02)
                return IsBlocked(new IPAddress(b[2..6]), false);
            return false;
        }
        return true;
    }

    /// <summary>Handler de HttpClient que só conecta a destinos permitidos (verifica o IP já resolvido, sem redirecionamentos).</summary>
    public static SocketsHttpHandler CreateHandler(Func<bool> allowPrivate)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        handler.ConnectCallback = async (ctx, ct) =>
        {
            var allow = allowPrivate();
            var requestHost = ctx.InitialRequestMessage.RequestUri?.IdnHost;
            var connectHost = ctx.DnsEndPoint.Host;

            // Via proxy HTTP: a conexão é com o proxy (infra confiável); verifica o destino real pelo DNS.
            if (requestHost is not null && !string.Equals(requestHost, connectHost, StringComparison.OrdinalIgnoreCase))
            {
                await EnsureAllowedAsync(requestHost, allow, ct);
                return await ConnectAsync(await ResolveAsync(connectHost, ct), ctx.DnsEndPoint.Port, ct);
            }

            var addresses = await EnsureAllowedAsync(connectHost, allow, ct);
            return await ConnectAsync(addresses, ctx.DnsEndPoint.Port, ct);
        };
        return handler;
    }

    /// <summary>
    /// Para conexões que não passam pelo HttpClient (SMTP/MailKit, LDAP): resolve o host e devolve os IPs
    /// permitidos, ou null se algum for proibido pela política (Security:AllowPrivateOutbound).
    /// </summary>
    public static async Task<IPAddress[]?> ResolveAllowedAsync(string host, bool allowPrivate, CancellationToken ct)
    {
        IPAddress[] addresses;
        try { addresses = await ResolveAsync(host, ct); }
        catch (SocketException) { return []; } // nome não existe: quem chamou trata como "inacessível"
        return addresses.Any(a => IsBlocked(a, allowPrivate)) ? null : addresses;
    }

    /// <summary>Abre um socket TCP já conectado a um dos IPs verificados (evita DNS rebinding entre a checagem e a conexão).</summary>
    public static async Task<Socket> ConnectSocketAsync(IPAddress[] addresses, int port, CancellationToken ct)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, port, ct);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
    {
        var h = host.Trim('[', ']');
        return IPAddress.TryParse(h, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(h, ct);
    }

    private static async Task<IPAddress[]> EnsureAllowedAsync(string host, bool allowPrivate, CancellationToken ct)
    {
        var addresses = await ResolveAsync(host, ct);
        // Se qualquer resposta do DNS for proibida, recusa tudo (evita truques com respostas mistas).
        if (addresses.Length == 0 || addresses.Any(a => IsBlocked(a, allowPrivate)))
            throw new HttpRequestException(
                $"Destino '{host}' não permitido pela política de segurança do servidor (Security:AllowPrivateOutbound).");
        return addresses;
    }

    private static async ValueTask<Stream> ConnectAsync(IPAddress[] addresses, int port, CancellationToken ct)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>Valida a URL do webhook do Teams: https e domínio Microsoft (configurável).</summary>
    public static string? ValidateTeamsUrl(string? url, string allowedHostsCsv)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return "Cole a URL completa (https://...) do webhook do Teams.";
        if (!string.IsNullOrEmpty(uri.UserInfo)) return "URL do webhook do Teams inválida.";
        var allowed = allowedHostsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (allowed.Length == 0) return null;
        var host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
        var ok = allowed.Any(s =>
        {
            var suffix = s.TrimStart('*', '.').ToLowerInvariant();
            return host == suffix || host.EndsWith("." + suffix, StringComparison.Ordinal);
        });
        return ok ? null : "A URL não parece ser de um Workflow do Teams (domínios aceitos: " + string.Join(", ", allowed) + ").";
    }
}

/// <summary>
/// Proteção contra CSRF sem exigir nada do frontend: requisições que alteram dados (POST/PUT/PATCH/DELETE)
/// em /api e qualquer requisição em /hubs precisam vir da mesma origem (cabeçalhos Sec-Fetch-Site/Origin,
/// enviados automaticamente pelos navegadores). /api/agent usa chave no cabeçalho e fica de fora.
/// </summary>
public static class SameOriginGuard
{
    public static bool IsAllowed(HttpRequest req)
    {
        var path = req.Path;
        var isHub = path.StartsWithSegments("/hubs");
        if (!isHub && !path.StartsWithSegments("/api")) return true;
        if (path.StartsWithSegments("/api/agent")) return true;
        if (!isHub && (HttpMethods.IsGet(req.Method) || HttpMethods.IsHead(req.Method) || HttpMethods.IsOptions(req.Method)))
            return true;
        return IsSameOrigin(req.Headers["Sec-Fetch-Site"].ToString(), req.Headers.Origin.ToString(),
            req.Scheme, req.Host.Value);
    }

    internal static bool IsSameOrigin(string? secFetchSite, string? origin, string scheme, string? host)
    {
        if (!string.IsNullOrEmpty(secFetchSite))
            return secFetchSite is "same-origin" or "none";
        // Navegador antigo (sem Sec-Fetch-*): compara Origin com o host da requisição.
        if (string.IsNullOrEmpty(origin)) return true; // cliente não-navegador
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var o)) return false; // inclui "null"
        return string.Equals(o.Authority, host, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Cabeçalhos de segurança (CSP, HSTS etc.).</summary>
public static class SecurityHeaders
{
    public static string DefaultCsp(HttpRequest req)
    {
        var ws = (req.IsHttps ? "wss://" : "ws://") + req.Host.Value;
        return "default-src 'self'; " +
               "script-src 'self'; " +
               // Leaflet usa style="" inline; fontes do Google Fonts.
               "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
               "font-src 'self' data: https://fonts.gstatic.com; " +
               // Mapa de fundo: OpenStreetMap.
               "img-src 'self' data: blob: https://tile.openstreetmap.org; " +
               // Busca de endereço/CEP pelo navegador (plano B quando o servidor não alcança esses serviços).
               $"connect-src 'self' {ws} https://nominatim.openstreetmap.org https://viacep.com.br; " +
               "frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'";
    }

    public static void Apply(HttpContext ctx, SecurityOptions opt, bool isDevelopment)
    {
        var h = ctx.Response.Headers;
        h.XContentTypeOptions = "nosniff";
        h.XFrameOptions = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        h["Cross-Origin-Opener-Policy"] = "same-origin";
        h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
        var csp = opt.ContentSecurityPolicy?.Trim();
        if (!string.Equals(csp, "off", StringComparison.OrdinalIgnoreCase))
            h.ContentSecurityPolicy = string.IsNullOrEmpty(csp) ? DefaultCsp(ctx.Request) : csp;
        if (opt.Hsts && !isDevelopment && ctx.Request.IsHttps)
            h.StrictTransportSecurity = "max-age=31536000";
    }
}

/// <summary>
/// Revalida o cookie de login a cada requisição (com cache curto): usuário removido/rebaixado perde o acesso,
/// e sessões do modo TV deixam de valer quando o link da TV é trocado.
/// </summary>
public static class SessionValidation
{
    public const string TvKeyClaim = "tvk";
    public const string TvUserId = "tv";
    /// <summary>Claim com o início do carimbo de segurança do usuário (muda ao trocar a senha).</summary>
    public const string StampClaim = "pws";
    public static string StampOf(string securityStamp) => securityStamp.Length > 16 ? securityStamp[..16] : securityStamp;
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    /// <summary>Impressão digital do token da TV guardada no cookie (não revela o token).</summary>
    public static string TvFingerprint(string token) => Keys.Hash("tv:" + token)[..32];

    private static string CacheKey(Guid tenantId, string id, string? role, string? tvk, string? stamp = null) =>
        $"sess|{tenantId}|{id}|{role}|{tvk}|{stamp}";

    /// <summary>Chamado ao trocar o link da TV: esquece o resultado em cache da sessão antiga.</summary>
    public static void ForgetTv(IMemoryCache cache, Guid tenantId, string oldToken) =>
        cache.Remove(CacheKey(tenantId, TvUserId, nameof(UserRole.Viewer), TvFingerprint(oldToken)));

    public static async Task ValidateAsync(CookieValidatePrincipalContext ctx)
    {
        var p = ctx.Principal;
        var id = p?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (p is null || id is null || !Guid.TryParse(p.FindFirstValue(Claims.Tenant), out var tenantId))
        {
            await RejectAsync(ctx);
            return;
        }
        var role = p.FindFirstValue(ClaimTypes.Role);
        var tvk = p.FindFirstValue(TvKeyClaim);
        var stamp = p.FindFirstValue(StampClaim);
        var services = ctx.HttpContext.RequestServices;
        var cache = services.GetRequiredService<IMemoryCache>();
        var key = CacheKey(tenantId, id, role, tvk, stamp);
        if (!cache.TryGetValue(key, out bool ok))
        {
            var db = services.GetRequiredService<AppDb>();
            ok = await IsValidAsync(db, tenantId, id, role, tvk, ctx.HttpContext.RequestAborted, stamp);
            cache.Set(key, ok, CacheFor);
        }
        if (!ok) await RejectAsync(ctx);
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext ctx)
    {
        ctx.RejectPrincipal();
        await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    public static async Task<bool> IsValidAsync(AppDb db, Guid tenantId, string id, string? role, string? tvk,
        CancellationToken ct = default, string? stamp = null)
    {
        if (id == TvUserId)
        {
            if (role != nameof(UserRole.Viewer) || string.IsNullOrEmpty(tvk)) return false;
            var token = await db.Tenants.Where(t => t.Id == tenantId).Select(t => t.TvToken).FirstOrDefaultAsync(ct);
            return token is not null && CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(TvFingerprint(token)), Encoding.ASCII.GetBytes(tvk));
        }
        if (!Guid.TryParse(id, out var userId)) return false;
        // Antes da autenticação terminar não há empresa no contexto: busca sem filtro e confere a empresa do cookie.
        var user = await db.Users.IgnoreQueryFilters().Where(u => u.Id == userId)
            .Select(u => new { u.TenantId, u.Role, u.SecurityStamp, u.Active }).FirstOrDefaultAsync(ct);
        // Sessão aberta antes de uma troca de senha (carimbo diferente) é encerrada.
        return user is not null && user.Active && user.TenantId == tenantId && user.Role.ToString() == role &&
               stamp is not null && StampOf(user.SecurityStamp) == stamp;
    }
}

/// <summary>
/// Troca de senha obrigatória (senha inicial ou redefinida pelo admin) garantida no servidor, não só na tela:
/// enquanto <see cref="User.MustChangePassword"/> estiver marcado, a sessão só acessa /api/auth/* (me, troca de senha,
/// sair) e a marca da empresa; o resto da API e o tempo real respondem 403.
/// </summary>
public static class PasswordChangeGate
{
    public const string Message = "Troque a sua senha antes de continuar (Minha senha).";
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    /// <summary>Caminhos que exigem a senha já trocada.</summary>
    public static bool AppliesTo(PathString path) =>
        (path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs")) &&
        !path.StartsWithSegments("/api/auth") && !path.StartsWithSegments("/api/branding") &&
        !path.StartsWithSegments("/api/tv") && !path.StartsWithSegments("/api/agent");

    public static async Task<bool> MustChangeAsync(AppDb db, Guid userId, CancellationToken ct = default) =>
        await db.Users.IgnoreQueryFilters().Where(u => u.Id == userId).Select(u => u.MustChangePassword).FirstOrDefaultAsync(ct);

    public static async Task<bool> IsBlockedAsync(HttpContext ctx)
    {
        if (ctx.User.Identity?.IsAuthenticated != true || !AppliesTo(ctx.Request.Path)) return false;
        if (!Guid.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return false; // TV
        // O carimbo muda ao trocar a senha: a chave nova força uma consulta nova (libera na hora).
        var key = $"mustpw|{userId}|{ctx.User.FindFirstValue(SessionValidation.StampClaim)}";
        var cache = ctx.RequestServices.GetRequiredService<IMemoryCache>();
        if (!cache.TryGetValue(key, out bool must))
        {
            must = await MustChangeAsync(ctx.RequestServices.GetRequiredService<AppDb>(), userId, ctx.RequestAborted);
            cache.Set(key, must, CacheFor);
        }
        return must;
    }
}

/// <summary>Regras de senha (mensagens em pt-BR para a tela).</summary>
public static class PasswordRules
{
    public const int MinLength = 10;

    /// <summary>Retorna null se a senha é aceitável, ou a mensagem explicando o problema.</summary>
    public static string? Validate(string? password, string email)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            return $"A nova senha precisa ter pelo menos {MinLength} caracteres.";
        if (password.Length > 512) return "A nova senha é longa demais.";
        if (password.Distinct().Count() < 4) return "A nova senha é muito repetitiva. Misture letras, números ou símbolos.";
        var lower = password.ToLowerInvariant();
        var local = email.Split('@')[0].ToLowerInvariant();
        if (local.Length >= 3 && lower.Contains(local)) return "A nova senha não pode conter o seu e-mail.";
        string[] common = ["1234567890", "0123456789", "senha12345", "password12", "qwertyuiop", "ativosti", "netmap", "admin12345"];
        if (common.Any(lower.Contains)) return "Essa senha é fácil de adivinhar. Escolha outra.";
        return null;
    }
}

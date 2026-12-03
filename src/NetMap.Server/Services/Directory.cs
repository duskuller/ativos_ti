using System.DirectoryServices.Protocols;
using System.Net;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

/// <summary>Usuário validado no AD.</summary>
public sealed record DirectoryUser(string Username, string DisplayName, string? Email, IReadOnlyList<string> Groups);

public enum DirectoryResult { Ok, InvalidCredentials, Unreachable, Error }

public sealed record DirectoryLogin(DirectoryResult Result, DirectoryUser? User, string? Message);

public interface IDirectoryAuthenticator
{
    Task<DirectoryLogin> AuthenticateAsync(DirectorySettings settings, string username, string password, CancellationToken ct);
}

/// <summary>Regras de login pelo AD que não dependem da rede (testáveis).</summary>
public static class DirectoryRules
{
    /// <summary>Separa "EMPRESA\joao", "joao@empresa.local" ou "joao" em (domínio, usuário).</summary>
    public static (string? Domain, string User) Split(string input)
    {
        var s = (input ?? "").Trim();
        var bs = s.IndexOf('\\');
        if (bs > 0) return (s[..bs], s[(bs + 1)..]);
        var at = s.LastIndexOf('@');
        if (at > 0) return (s[(at + 1)..], s[..at]);
        return (null, s);
    }

    /// <summary>O domínio digitado corresponde a esta configuração? (DNS ou NetBIOS, sem diferenciar maiúsculas)</summary>
    public static bool Matches(DirectorySettings d, string? domain) =>
        domain is null ||
        string.Equals(domain, d.Domain, StringComparison.OrdinalIgnoreCase) ||
        (!string.IsNullOrWhiteSpace(d.NetbiosName) && string.Equals(domain, d.NetbiosName, StringComparison.OrdinalIgnoreCase));

    public static string BaseDnOf(DirectorySettings d) =>
        !string.IsNullOrWhiteSpace(d.BaseDn) ? d.BaseDn!.Trim()
            : string.Join(",", d.Domain.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(p => "DC=" + p));

    /// <summary>O usuário pertence ao grupo? Aceita o nome do grupo ("TI-Admins") ou o DN completo.</summary>
    public static bool InGroup(IEnumerable<string> memberOf, string? group)
    {
        if (string.IsNullOrWhiteSpace(group)) return false;
        var g = group.Trim();
        foreach (var dn in memberOf)
        {
            if (string.Equals(dn, g, StringComparison.OrdinalIgnoreCase)) return true;
            var cn = dn.Split(',', 2)[0];
            if (cn.StartsWith("CN=", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(cn[3..], g, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>Perfil pelo grupo: Admin se está no grupo de administradores; Viewer se no de visualização (ou se ele estiver vazio).</summary>
    public static UserRole? RoleFor(DirectorySettings d, IReadOnlyList<string> memberOf)
    {
        if (InGroup(memberOf, d.AdminGroup)) return UserRole.Admin;
        if (string.IsNullOrWhiteSpace(d.ViewerGroup) || InGroup(memberOf, d.ViewerGroup)) return UserRole.Viewer;
        return null;
    }

    /// <summary>Chave do contador de senhas erradas do AD: empresa + usuário (sem o domínio digitado).</summary>
    public static string LockoutKey(DirectorySettings d, string login) =>
        $"loginfail|ad|{d.TenantId}|{Split(login).User.Trim().ToLowerInvariant()}";

    /// <summary>
    /// E-mail para um usuário do AD criado no primeiro login (o e-mail é único no servidor inteiro):
    /// o do AD; se já usado, usuario@dominio.ad; se ainda assim usado, com um sufixo aleatório curto (nunca dá erro 500).
    /// </summary>
    public static async Task<string> FreeEmailAsync(Microsoft.EntityFrameworkCore.DbContext db, string? adMail, string sam, string domain)
    {
        var users = db.Set<User>().IgnoreQueryFilters();
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(adMail)) candidates.Add(adMail.Trim().ToLowerInvariant());
        candidates.Add($"{sam}@{domain}".ToLowerInvariant());
        candidates.Add($"{sam}@{domain}.ad".ToLowerInvariant());
        foreach (var c in candidates)
            if (!await users.AnyAsync(u => u.Email == c)) return c;
        while (true)
        {
            var c = $"{sam}.{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(3)).ToLowerInvariant()}@{domain}.ad"
                .ToLowerInvariant();
            if (!await users.AnyAsync(u => u.Email == c)) return c;
        }
    }

    /// <summary>Escapa um valor para filtro LDAP (RFC 4515).</summary>
    public static string Escape(string v)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in v)
            sb.Append(c switch { '\\' => @"\5c", '*' => @"\2a", '(' => @"\28", ')' => @"\29", '\0' => @"\00", _ => c.ToString() });
        return sb.ToString();
    }
}

/// <summary>Login no AD por LDAP: faz o bind com o próprio usuário e lê nome, e-mail e grupos.</summary>
public sealed class LdapDirectoryAuthenticator(ILogger<LdapDirectoryAuthenticator> log,
    Microsoft.Extensions.Options.IOptions<SecurityOptions> security) : IDirectoryAuthenticator
{
    public async Task<DirectoryLogin> AuthenticateAsync(DirectorySettings d, string username, string password, CancellationToken ct)
    {
        // O servidor do AD é digitado na tela: mesma proteção contra SSRF do Zabbix/Teams (no SaaS, sem rede interna).
        var allowed = await OutboundGuard.ResolveAllowedAsync(d.Host, security.Value.AllowPrivateOutbound, ct);
        if (allowed is null)
            return new(DirectoryResult.Error, null,
                "Servidor do AD não permitido pela política de segurança do servidor (Security:AllowPrivateOutbound).");
        return await Task.Run(() => Authenticate(d, username, password), ct);
    }

    private DirectoryLogin Authenticate(DirectorySettings d, string username, string password)
    {
        if (string.IsNullOrEmpty(password)) return new(DirectoryResult.InvalidCredentials, null, null);
        var (_, user) = DirectoryRules.Split(username);
        if (user.Length == 0 || user.Length > 256) return new(DirectoryResult.InvalidCredentials, null, null);
        var upn = $"{user}@{d.Domain}";
        try
        {
            using var conn = new LdapConnection(new LdapDirectoryIdentifier(d.Host, d.Port))
            {
                AuthType = AuthType.Basic,
                Timeout = TimeSpan.FromSeconds(10),
            };
            conn.SessionOptions.ProtocolVersion = 3;
            conn.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
            if (d.UseSsl) conn.SessionOptions.SecureSocketLayer = true;
            // Bind simples com o UPN (joao@empresa.local) — aceito pelo AD.
            conn.Bind(new NetworkCredential(upn, password));

            var filter = $"(&(objectClass=user)(|(sAMAccountName={DirectoryRules.Escape(user)})(userPrincipalName={DirectoryRules.Escape(upn)})))";
            var req = new SearchRequest(DirectoryRules.BaseDnOf(d), filter, SearchScope.Subtree,
                "sAMAccountName", "displayName", "mail", "memberOf", "userPrincipalName", "cn", "uid");
            var res = (SearchResponse)conn.SendRequest(req);
            var entry = res.Entries.Cast<SearchResultEntry>().FirstOrDefault();
            if (entry is null)
                return new(DirectoryResult.Ok, new DirectoryUser(user, user, null, []), null);

            string? Attr(string name) => entry.Attributes.Contains(name) && entry.Attributes[name].Count > 0
                ? entry.Attributes[name][0]?.ToString() : null;
            var groups = new List<string>();
            if (entry.Attributes.Contains("memberOf"))
                foreach (var v in entry.Attributes["memberOf"].GetValues(typeof(string))) groups.Add((string)v);
            return new(DirectoryResult.Ok,
                new DirectoryUser(Attr("sAMAccountName") ?? Attr("uid") ?? user, Attr("displayName") ?? Attr("cn") ?? user, Attr("mail"), groups),
                null);
        }
        catch (LdapException ex) when (ex.ErrorCode == 49)
        {
            return new(DirectoryResult.InvalidCredentials, null, null);
        }
        catch (LdapException ex) when (ex.ErrorCode is 81 or 91)
        {
            log.LogWarning("AD inacessível ({Host}:{Port}): {Msg}", d.Host, d.Port, ex.Message);
            return new(DirectoryResult.Unreachable, null, $"Não foi possível conectar ao servidor do AD ({d.Host}:{d.Port}).");
        }
        catch (Exception ex) when (ex is LdapException or DirectoryOperationException or DllNotFoundException or PlatformNotSupportedException)
        {
            log.LogWarning(ex, "Falha no login pelo AD");
            return new(DirectoryResult.Error, null, "O AD recusou a consulta: " + ex.Message);
        }
    }
}

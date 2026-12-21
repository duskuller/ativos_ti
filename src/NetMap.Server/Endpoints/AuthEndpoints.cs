using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NetMap.Server.Data;
using NetMap.Server.Services;

namespace NetMap.Server.Endpoints;

public static class AuthEndpoints
{
    public sealed record LoginInput(string Email, string Password);
    public sealed record MeDto(string Name, string Email, UserRole Role, string TenantName, bool MustChangePassword = false,
        UserSource Source = UserSource.Local, IReadOnlyDictionary<string, string>? CategoryLabels = null,
        string? Version = null);
    public sealed record ChangePasswordInput(string CurrentPassword, string NewPassword);

    // Hash de uma senha qualquer: usado quando o e-mail não existe, para a resposta levar o mesmo tempo
    // (não revela quais e-mails estão cadastrados).
    private static readonly User DummyUser = new() { Email = "dummy@ativosti.invalid" };
    private static readonly string DummyHash = new PasswordHasher<User>().HashPassword(DummyUser, Guid.NewGuid().ToString());

    private const int MaxFailuresPerEmail = 20;

    public static void MapAuth(this WebApplication app)
    {
        var g = app.MapGroup("/api/auth");

        g.MapPost("/login", async (LoginInput input, AppDb db, HttpContext http, IMemoryCache cache,
            IDirectoryAuthenticator directory) =>
        {
            // "E-mail ou usuário": e-mail de usuário local, ou EMPRESA\joao / joao@empresa.local / joao para o AD.
            var login = (input.Email ?? "").Trim();
            var key = login.ToLowerInvariant();
            if (key.Length is 0 or > 254 || (input.Password?.Length ?? 0) > 512) return Results.Unauthorized();
            // Além do limite por IP: no máximo 20 senhas erradas por login a cada 15 min (ataque distribuído).
            var failKey = "loginfail|" + key;
            if (cache.TryGetValue(failKey, out int fails) && fails >= MaxFailuresPerEmail)
                return Results.Json(new { error = "Muitas tentativas. Aguarde alguns minutos." }, statusCode: 429);
            void Fail() => cache.Set(failKey, fails + 1, TimeSpan.FromMinutes(15));
            var hasher = new PasswordHasher<User>();

            // 1) Usuário local (cadastrado no Ativos TI). Login acontece antes de sabermos a empresa: busca sem filtro.
            var user = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Email == key && u.Source == UserSource.Local);
            if (user is not null)
            {
                var check = hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password ?? "");
                if (check == PasswordVerificationResult.Failed || !user.Active)
                {
                    Fail();
                    return check == PasswordVerificationResult.Failed ? Results.Unauthorized()
                        : Results.Json(new { error = "Usuário desativado. Fale com o administrador." }, statusCode: 403);
                }
                cache.Remove(failKey);
                if (check == PasswordVerificationResult.SuccessRehashNeeded) user.PasswordHash = hasher.HashPassword(user, input.Password!);
                return await CompleteLoginAsync(db, http, user);
            }

            // 2) Active Directory: acha a configuração pelo domínio digitado.
            var (domain, _) = DirectoryRules.Split(login);
            var dirs = (await db.DirectorySettings.IgnoreQueryFilters().Where(d => d.Enabled).ToListAsync())
                .Where(d => DirectoryRules.Matches(d, domain)).ToList();
            if (dirs.Count != 1)
            {
                hasher.VerifyHashedPassword(DummyUser, DummyHash, input.Password ?? "");
                Fail();
                return Results.Unauthorized();
            }
            var dir = dirs[0];
            // Contador de erros do AD pela conta (empresa + usuário), não pelo texto digitado: EMPRESA\joao, joao e
            // joao@empresa.local somam juntos (senão cada forma ganharia 20 tentativas e travaria a conta no AD mais rápido).
            var adFailKey = DirectoryRules.LockoutKey(dir, login);
            if (cache.TryGetValue(adFailKey, out int adFails) && adFails >= MaxFailuresPerEmail)
                return Results.Json(new { error = "Muitas tentativas. Aguarde alguns minutos." }, statusCode: 429);
            void FailAd() => cache.Set(adFailKey, adFails + 1, TimeSpan.FromMinutes(15));
            var result = await directory.AuthenticateAsync(dir, login, input.Password ?? "", http.RequestAborted);
            if (result.Result == DirectoryResult.InvalidCredentials) { FailAd(); return Results.Unauthorized(); }
            // Sem detalhes para quem ainda não entrou (endereço/porta do AD, mensagens do servidor LDAP):
            // o motivo fica no log e aparece no "Testar" da tela Active Directory.
            if (result.Result != DirectoryResult.Ok || result.User is null)
                return Results.Json(new { error = "Não foi possível validar no AD agora. Tente de novo ou fale com o administrador." },
                    statusCode: 503);

            var role = DirectoryRules.RoleFor(dir, result.User.Groups);
            if (role is null)
            {
                FailAd();
                return Results.Json(new { error = "Seu usuário do AD não está nos grupos liberados para o Ativos TI." }, statusCode: 403);
            }
            cache.Remove(adFailKey);
            var sam = result.User.Username.ToLowerInvariant();
            var adUser = await db.Users.IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.TenantId == dir.TenantId && u.Source == UserSource.Directory && u.Username == sam);
            if (adUser is null)
            {
                var email = await DirectoryRules.FreeEmailAsync(db, result.User.Email, sam, dir.Domain);
                adUser = new User { TenantId = dir.TenantId, Source = UserSource.Directory, Username = sam, Email = email };
                db.Users.Add(adUser);
            }
            if (!adUser.Active) return Results.Json(new { error = "Usuário desativado. Fale com o administrador." }, statusCode: 403);
            adUser.Name = result.User.DisplayName;
            if (adUser.Role != role.Value) adUser.SecurityStamp = Guid.NewGuid().ToString("N");
            adUser.Role = role.Value; // o perfil acompanha os grupos do AD a cada login
            return await CompleteLoginAsync(db, http, adUser);
        }).RequireRateLimiting("login");

        g.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });

        // Troca da própria senha. Encerra as outras sessões do usuário (o carimbo de segurança muda).
        g.MapPost("/password", async (ChangePasswordInput input, ClaimsPrincipal principal, AppDb db, HttpContext http,
            IMemoryCache cache) =>
        {
            if (!Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return Results.Json(new { error = "A sessão da TV não tem senha para trocar." }, statusCode: 403);
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
            if (user is null) return Results.Unauthorized();
            if (user.Source == UserSource.Directory)
                return Results.BadRequest(new { error = "Sua senha é a do AD (rede da empresa). Troque-a no Windows." });

            var failKey = "pwfail|" + user.Id;
            if (cache.TryGetValue(failKey, out int fails) && fails >= 10)
                return Results.Json(new { error = "Muitas tentativas. Aguarde alguns minutos." }, statusCode: 429);
            var hasher = new PasswordHasher<User>();
            if ((input.CurrentPassword?.Length ?? 0) > 512 ||
                hasher.VerifyHashedPassword(user, user.PasswordHash, input.CurrentPassword ?? "") == PasswordVerificationResult.Failed)
            {
                cache.Set(failKey, fails + 1, TimeSpan.FromMinutes(15));
                return Results.BadRequest(new { error = "A senha atual não confere." });
            }
            if (PasswordRules.Validate(input.NewPassword, user.Email) is { } problem) return Results.BadRequest(new { error = problem });
            if (hasher.VerifyHashedPassword(user, user.PasswordHash, input.NewPassword) != PasswordVerificationResult.Failed)
                return Results.BadRequest(new { error = "A nova senha precisa ser diferente da atual." });

            cache.Remove(failKey);
            user.PasswordHash = hasher.HashPassword(user, input.NewPassword);
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            user.MustChangePassword = false;
            await db.SaveChangesAsync();
            // Renova o cookie desta sessão com o carimbo novo; as demais deixam de valer.
            await SignInAsync(http, user.Id.ToString(), user.Name, user.Email, user.Role, user.TenantId,
                stamp: SessionValidation.StampOf(user.SecurityStamp));
            return Results.NoContent();
        }).RequireAuthorization().RequireRateLimiting("login");

        g.MapGet("/me", async (ClaimsPrincipal user, AppDb db) =>
        {
            var tenantId = Guid.Parse(user.FindFirstValue(Claims.Tenant)!);
            var tenant = await db.Tenants.FirstAsync(t => t.Id == tenantId);
            var info = Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var uid)
                ? await db.Users.Where(u => u.Id == uid).Select(u => new { u.MustChangePassword, u.Source }).FirstOrDefaultAsync()
                : null;
            var mustChange = info?.MustChangePassword ?? false;
            var labels = (await MonitoringScope.LoadAsync(db, tenantId)).CustomLabels();
            return Results.Ok(new MeDto(user.FindFirstValue(ClaimTypes.Name) ?? "",
                user.FindFirstValue(ClaimTypes.Email) ?? "",
                Enum.Parse<UserRole>(user.FindFirstValue(ClaimTypes.Role) ?? nameof(UserRole.Viewer)), tenant.Name, mustChange,
                info?.Source ?? UserSource.Local, labels, ManagementEndpoints.ServerVersion));
        }).RequireAuthorization();

        // Modo TV: o link com a chave cria uma sessão somente leitura e abre o painel.
        app.MapGet("/api/tv/enter", async (string? k, string? visao, AppDb db, HttpContext http) =>
        {
            if (string.IsNullOrWhiteSpace(k)) return Results.Redirect("/login");
            var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.TvToken == k);
            if (tenant is null) return Results.Redirect("/login?tv=invalido");
            // Já logado como usuário: não troca a sessão (um link de TV de outra empresa não "desloga" o admin).
            if (http.User.Identity?.IsAuthenticated == true &&
                http.User.FindFirstValue(ClaimTypes.NameIdentifier) != SessionValidation.TvUserId)
                return Results.Redirect(TvTarget(visao));
            // A sessão guarda a impressão digital do token: ao gerar um link novo, as TVs antigas perdem acesso.
            await SignInAsync(http, SessionValidation.TvUserId, "TV", "", UserRole.Viewer, tenant.Id, persistentDays: 365,
                tvKey: SessionValidation.TvFingerprint(tenant.TvToken));
            return Results.Redirect(TvTarget(visao));
        }).RequireRateLimiting("login");
    }

    /// <summary>Visão inicial da TV (?visao=destaques|completa|mapa|wifi); qualquer outro valor é ignorado.</summary>
    private static string TvTarget(string? visao) =>
        visao is "destaques" or "completa" or "mapa" or "wifi" ? "/tv?visao=" + visao : "/tv";

    private static async Task<IResult> CompleteLoginAsync(AppDb db, HttpContext http, User user)
    {
        user.LastLoginAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var tenant = await db.Tenants.FirstAsync(t => t.Id == user.TenantId);
        await SignInAsync(http, user.Id.ToString(), user.Name, user.Email, user.Role, tenant.Id,
            stamp: SessionValidation.StampOf(user.SecurityStamp));
        var labels = (await MonitoringScope.LoadAsync(db, user.TenantId)).CustomLabels();
        return Results.Ok(new MeDto(user.Name, user.Email, user.Role, tenant.Name, user.MustChangePassword, user.Source, labels, ManagementEndpoints.ServerVersion));
    }

    private static Task SignInAsync(HttpContext http, string id, string name, string email, UserRole role, Guid tenantId,
        int persistentDays = 14, string? tvKey = null, string? stamp = null)
    {
        List<Claim> claims =
        [
            new Claim(ClaimTypes.NameIdentifier, id),
            new Claim(ClaimTypes.Name, name),
            new Claim(ClaimTypes.Email, email),
            new Claim(ClaimTypes.Role, role.ToString()),
            new Claim(Claims.Tenant, tenantId.ToString()),
        ];
        if (tvKey is not null) claims.Add(new Claim(SessionValidation.TvKeyClaim, tvKey));
        if (stamp is not null) claims.Add(new Claim(SessionValidation.StampClaim, stamp));
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(persistentDays) });
    }
}

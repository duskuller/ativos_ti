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
    public sealed record MeDto(string Name, string Email, UserRole Role, string TenantName);

    // Hash de uma senha qualquer: usado quando o e-mail não existe, para a resposta levar o mesmo tempo
    // (não revela quais e-mails estão cadastrados).
    private static readonly User DummyUser = new() { Email = "dummy@netmap.invalid" };
    private static readonly string DummyHash = new PasswordHasher<User>().HashPassword(DummyUser, Guid.NewGuid().ToString());

    private const int MaxFailuresPerEmail = 20;

    public static void MapAuth(this WebApplication app)
    {
        var g = app.MapGroup("/api/auth");

        g.MapPost("/login", async (LoginInput input, AppDb db, HttpContext http, IMemoryCache cache) =>
        {
            var email = (input.Email ?? "").Trim().ToLowerInvariant();
            if (email.Length > 254 || (input.Password?.Length ?? 0) > 512) return Results.Unauthorized();
            // Além do limite por IP: no máximo 20 senhas erradas por e-mail a cada 15 min (ataque distribuído).
            var failKey = "loginfail|" + email;
            if (cache.TryGetValue(failKey, out int fails) && fails >= MaxFailuresPerEmail)
                return Results.Json(new { error = "Muitas tentativas. Aguarde alguns minutos." }, statusCode: 429);
            void Fail() => cache.Set(failKey, fails + 1, TimeSpan.FromMinutes(15));
            // Login acontece antes de sabermos a empresa: busca sem filtro de empresa.
            var user = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Email == email);
            var hasher = new PasswordHasher<User>();
            if (user is null)
            {
                hasher.VerifyHashedPassword(DummyUser, DummyHash, input.Password ?? "");
                Fail();
                return Results.Unauthorized();
            }
            var check = hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password ?? "");
            if (check == PasswordVerificationResult.Failed)
            {
                Fail();
                return Results.Unauthorized();
            }
            cache.Remove(failKey);
            if (check == PasswordVerificationResult.SuccessRehashNeeded)
            {
                user.PasswordHash = hasher.HashPassword(user, input.Password!);
                await db.SaveChangesAsync();
            }
            var tenant = await db.Tenants.FirstAsync(t => t.Id == user.TenantId);
            await SignInAsync(http, user.Id.ToString(), user.Name, user.Email, user.Role, tenant.Id);
            return Results.Ok(new MeDto(user.Name, user.Email, user.Role, tenant.Name));
        }).RequireRateLimiting("login");

        g.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });

        g.MapGet("/me", async (ClaimsPrincipal user, AppDb db) =>
        {
            var tenantId = Guid.Parse(user.FindFirstValue(Claims.Tenant)!);
            var tenant = await db.Tenants.FirstAsync(t => t.Id == tenantId);
            return Results.Ok(new MeDto(user.FindFirstValue(ClaimTypes.Name) ?? "",
                user.FindFirstValue(ClaimTypes.Email) ?? "",
                Enum.Parse<UserRole>(user.FindFirstValue(ClaimTypes.Role) ?? nameof(UserRole.Viewer)), tenant.Name));
        }).RequireAuthorization();

        // Modo TV: o link com a chave cria uma sessão somente leitura e abre o painel.
        app.MapGet("/api/tv/enter", async (string? k, AppDb db, HttpContext http) =>
        {
            if (string.IsNullOrWhiteSpace(k)) return Results.Redirect("/login");
            var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.TvToken == k);
            if (tenant is null) return Results.Redirect("/login?tv=invalido");
            // Já logado como usuário: não troca a sessão (um link de TV de outra empresa não "desloga" o admin).
            if (http.User.Identity?.IsAuthenticated == true &&
                http.User.FindFirstValue(ClaimTypes.NameIdentifier) != SessionValidation.TvUserId)
                return Results.Redirect("/tv");
            // A sessão guarda a impressão digital do token: ao gerar um link novo, as TVs antigas perdem acesso.
            await SignInAsync(http, SessionValidation.TvUserId, "TV", "", UserRole.Viewer, tenant.Id, persistentDays: 365,
                tvKey: SessionValidation.TvFingerprint(tenant.TvToken));
            return Results.Redirect("/tv");
        }).RequireRateLimiting("login");
    }

    private static Task SignInAsync(HttpContext http, string id, string name, string email, UserRole role, Guid tenantId,
        int persistentDays = 14, string? tvKey = null)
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
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(persistentDays) });
    }
}

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;

namespace NetMap.Server.Endpoints;

public static class AuthEndpoints
{
    public sealed record LoginInput(string Email, string Password);
    public sealed record MeDto(string Name, string Email, UserRole Role, string TenantName);

    public static void MapAuth(this WebApplication app)
    {
        var g = app.MapGroup("/api/auth");

        g.MapPost("/login", async (LoginInput input, AppDb db, HttpContext http) =>
        {
            var email = (input.Email ?? "").Trim().ToLowerInvariant();
            // Login acontece antes de sabermos a empresa: busca sem filtro de empresa.
            var user = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Email == email);
            if (user is null) return Results.Unauthorized();
            var hasher = new PasswordHasher<User>();
            var check = hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password ?? "");
            if (check == PasswordVerificationResult.Failed) return Results.Unauthorized();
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
            await SignInAsync(http, "tv", "TV", "", UserRole.Viewer, tenant.Id, persistentDays: 365);
            return Results.Redirect("/tv");
        }).RequireRateLimiting("login");
    }

    private static Task SignInAsync(HttpContext http, string id, string name, string email, UserRole role, Guid tenantId,
        int persistentDays = 14)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, id),
            new Claim(ClaimTypes.Name, name),
            new Claim(ClaimTypes.Email, email),
            new Claim(ClaimTypes.Role, role.ToString()),
            new Claim(Claims.Tenant, tenantId.ToString()),
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(persistentDays) });
    }
}

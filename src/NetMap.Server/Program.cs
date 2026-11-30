using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Endpoints;
using NetMap.Server.Services;
using NetMap.Shared;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;
var config = builder.Configuration;

// JSON: camelCase + enums como texto (mesmo formato do agente e do frontend).
services.ConfigureHttpJsonOptions(o =>
{
    var d = JsonDefaults.Options;
    o.SerializerOptions.PropertyNamingPolicy = d.PropertyNamingPolicy;
    foreach (var c in d.Converters) o.SerializerOptions.Converters.Add(c);
});

services.AddHttpContextAccessor();
services.AddScoped<TenantContext>();
services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
services.AddDbContext<AppDb>(o => o.UseNpgsql(config.GetConnectionString("Default")));
services.AddDataProtection().SetApplicationName("NetMap").PersistKeysToDbContext<AppDb>();

services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "netmap";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.SlidingExpiration = true;
        // API responde 401/403 em vez de redirecionar para uma página de login.
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
    });
services.AddAuthorizationBuilder()
    .AddPolicy("admin", p => p.RequireRole(nameof(UserRole.Admin)));

services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

services.AddSignalR().AddJsonProtocol(o =>
{
    o.PayloadSerializerOptions.PropertyNamingPolicy = JsonDefaults.Options.PropertyNamingPolicy;
    foreach (var c in JsonDefaults.Options.Converters) o.PayloadSerializerOptions.Converters.Add(c);
});

services.AddHttpClient("teams", c => c.Timeout = TimeSpan.FromSeconds(15));
services.AddHttpClient("zabbix", c => c.Timeout = TimeSpan.FromSeconds(30));
services.AddHttpClient("geo", c =>
{
    c.Timeout = TimeSpan.FromSeconds(10);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("NetMap/1.0 (monitoramento de rede)");
});

services.AddScoped<DashboardBuilder>();
services.AddScoped<IngestionService>();
services.AddSingleton<StatusBroadcaster>();
services.AddSingleton<NotificationQueue>();
services.AddSingleton<INotificationSender, EmailSender>();
services.AddSingleton<INotificationSender, TeamsSender>();
services.AddSingleton<ZabbixClient>();
services.AddSingleton<Geocoder>();
services.AddHostedService<NotificationDispatcher>();
services.AddHostedService<AgentWatchdog>();
services.AddHostedService<DemoSimulator>();

services.Configure<ForwardedHeadersOptions>(o =>
{
    // Atrás de IIS/Caddy/Nginx: respeita o esquema (https) e o IP real do cliente.
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

await Seeder.RunAsync(app.Services, config, app.Logger);

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler(e => e.Run(ctx =>
{
    ctx.Response.StatusCode = 500;
    return ctx.Response.WriteAsJsonAsync(new { error = "Erro interno. Consulte o log do servidor." });
}));

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.MapAuth();
app.MapAgentApi();
app.MapManagement();
app.MapHub<StatusHub>("/hubs/status");

// Rotas do frontend (React Router): qualquer caminho que não seja API devolve o index.html.
app.MapFallback(async ctx =>
{
    if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/hubs"))
    {
        ctx.Response.StatusCode = 404;
        return;
    }
    var index = Path.Combine(app.Environment.WebRootPath ?? "wwwroot", "index.html");
    if (!File.Exists(index))
    {
        ctx.Response.ContentType = "text/plain; charset=utf-8";
        await ctx.Response.WriteAsync("NetMap: frontend não compilado. Rode 'npm run build' na pasta web/.");
        return;
    }
    ctx.Response.ContentType = "text/html; charset=utf-8";
    await ctx.Response.SendFileAsync(index);
});

app.Run();

public partial class Program;

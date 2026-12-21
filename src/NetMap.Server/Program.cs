using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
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

var security = config.GetSection("Security").Get<SecurityOptions>() ?? new SecurityOptions();
services.Configure<SecurityOptions>(config.GetSection("Security"));
services.AddMemoryCache();
services.AddHttpContextAccessor();
services.AddScoped<TenantContext>();
services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
services.AddDbContext<AppDb>(o => o.UseNpgsql(config.GetConnectionString("Default")));
// Chaves do Data Protection (cookies e segredos do SecretBox) ficam no banco. Com Security:KeyProtectionCertificate*,
// elas são criptografadas com um certificado: um backup do banco sozinho não abre a senha do SMTP nem os tokens.
var dataProtection = services.AddDataProtection().SetApplicationName("AtivosTI").PersistKeysToDbContext<AppDb>();
var keyCertificate = KeyProtection.Load(security);
if (keyCertificate is not null)
    dataProtection.ProtectKeysWithCertificate(keyCertificate).UnprotectKeysWithAnyCertificate(keyCertificate);

services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "ativosti";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.SlidingExpiration = true;
        // Revalida a sessão (usuário removido/rebaixado, link da TV trocado).
        o.Events.OnValidatePrincipal = SessionValidation.ValidateAsync;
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
    // Chamadas que saem do servidor a pedido do admin (geocodificação, Zabbix, teste de canal):
    // limite por empresa, para o servidor não virar ferramenta de varredura/spam nem ser banido pelo Nominatim.
    o.AddPolicy("outbound", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirst(Claims.Tenant)?.Value ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
    // Coletor de atualizações (1 envio por PC por dia; muitos PCs atrás do mesmo NAT no SaaS): limite por IP folgado.
    o.AddPolicy("collector", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
    // E-mail de teste vai para qualquer endereço digitado: limite baixo para não virar ferramenta de spam.
    o.AddPolicy("emailtest", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirst(Claims.Tenant)?.Value ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
});

services.AddSignalR().AddJsonProtocol(o =>
{
    o.PayloadSerializerOptions.PropertyNamingPolicy = JsonDefaults.Options.PropertyNamingPolicy;
    foreach (var c in JsonDefaults.Options.Converters) o.PayloadSerializerOptions.Converters.Add(c);
});

// Zabbix e Teams chamam URLs informadas pelo admin: protegidos contra SSRF (ver Security:AllowPrivateOutbound).
services.AddHttpClient("teams", c => { c.Timeout = TimeSpan.FromSeconds(15); c.MaxResponseContentBufferSize = 1 << 20; })
    .ConfigurePrimaryHttpMessageHandler(() => OutboundGuard.CreateHandler(() => security.AllowPrivateOutbound));
// O token do bot vai no caminho da URL (api.telegram.org/bot<token>/...): sem os logs padrão do HttpClient,
// que registram a URL completa em nível Information (o token iria parar no log do servidor).
services.AddHttpClient("telegram", c => { c.Timeout = TimeSpan.FromSeconds(15); c.MaxResponseContentBufferSize = 1 << 20; })
    .ConfigurePrimaryHttpMessageHandler(() => OutboundGuard.CreateHandler(() => security.AllowPrivateOutbound))
    .RemoveAllLoggers();
services.AddHttpClient("zabbix", c => { c.Timeout = TimeSpan.FromSeconds(30); c.MaxResponseContentBufferSize = 64 << 20; })
    .ConfigurePrimaryHttpMessageHandler(() => OutboundGuard.CreateHandler(() => security.AllowPrivateOutbound));
services.AddHttpClient("geo", c =>
{
    c.Timeout = TimeSpan.FromSeconds(10);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("AtivosTI/1.0 (monitoramento de rede)");
});

services.AddScoped<DashboardBuilder>();
services.AddScoped<IngestionService>();
services.AddHttpClient("xiq", c => { c.Timeout = TimeSpan.FromSeconds(30); c.MaxResponseContentBufferSize = 32 << 20; })
    .ConfigurePrimaryHttpMessageHandler(() => OutboundGuard.CreateHandler(() => security.AllowPrivateOutbound));
services.AddSingleton<IXiqClient, XiqClient>();
services.AddScoped<WifiSync>();
services.AddScoped<SlaTracker>();
services.AddScoped<ExpiryChecker>();
services.AddScoped<MaintenanceCloser>();
services.AddScoped<SlaReportBuilder>();
services.AddScoped<ReportBuilder>();
services.AddSingleton<StatusBroadcaster>();
services.AddSingleton<NotificationQueue>();
services.AddSingleton<INotificationSender, EmailSender>();
services.AddSingleton<INotificationSender, TeamsSender>();
services.AddSingleton<INotificationSender, TelegramSender>();
services.AddSingleton<SecretBox>();
services.AddSingleton(sp => (EmailSender)sp.GetServices<INotificationSender>().First(x => x is EmailSender));
services.AddSingleton<ZabbixClient>();
services.AddSingleton<Geocoder>();
services.AddSingleton<IDirectoryAuthenticator, LdapDirectoryAuthenticator>();
services.AddHostedService<NotificationDispatcher>();
services.AddHostedService<AgentWatchdog>();
services.AddHostedService<DemoSimulator>();
services.AddHostedService<SlaMonthlyReporter>();
services.AddHostedService<ExpiryWatcher>();
services.AddHostedService<TrafficHistoryCleaner>();
services.AddHostedService<WifiPoller>();
services.AddHostedService<MaintenanceWatcher>();
// Acesso remoto (MeshCentral em serviço separado). Sem configuração válida: menu/coluna somem e nada roda.
var remoteOptions = config.GetSection("Remote").Get<RemoteOptions>() ?? new RemoteOptions();
services.AddSingleton(remoteOptions);
services.AddSingleton<IMeshClient>(_ => new MeshControlClient(ct => MeshWebSocketTransport.ConnectAsync(remoteOptions, DateTimeOffset.UtcNow, ct)));
services.AddSingleton<RemoteService>();
if (remoteOptions.IsUsable(out _)) services.AddHostedService<RemoteStatusPoller>();

services.Configure<ForwardedHeadersOptions>(o =>
{
    // Atrás de Caddy/Nginx: respeita o esquema (https) e o IP real do cliente — mas só se o pedido
    // vier de um proxy confiável (Security:TrustedProxies). Senão qualquer um forjaria X-Forwarded-For
    // e escaparia do limite de tentativas de login. Padrão: só loopback (IIS fora de processo).
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    var trusted = security.TrustedProxies.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    if (trusted.Contains("*"))
    {
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    }
    else
    {
        foreach (var t in trusted)
        {
            if (t.Contains('/')) o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(t));
            else o.KnownProxies.Add(IPAddress.Parse(t));
        }
    }
});

services.AddSingleton<LicenseState>();

var app = builder.Build();

if (keyCertificate is null)
    app.Logger.LogInformation("Chaves de criptografia guardadas no banco SEM certificado: quem tiver um backup do banco consegue abrir " +
        "os segredos (senha do SMTP, tokens). Recomendado: Security:KeyProtectionCertificateThumbprint (Windows) ou " +
        "Security:KeyProtectionCertificatePath/Password (Linux/Docker).");
else
    app.Logger.LogInformation("Chaves de criptografia protegidas pelo certificado {Thumbprint}.", keyCertificate.Thumbprint);

await Seeder.RunAsync(app.Services, config, app.Logger);

app.UseForwardedHeaders();
// Licenciamento: só age quando hospedado no IIS; sem licença válida, mostra "Sistema em atualização".
app.UseMiddleware<LicenseGuardMiddleware>();
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler(e => e.Run(ctx =>
{
    ctx.Response.StatusCode = 500;
    return ctx.Response.WriteAsJsonAsync(new { error = "Erro interno. Consulte o log do servidor." });
}));

var isDev = app.Environment.IsDevelopment();
app.Use(async (ctx, next) =>
{
    SecurityHeaders.Apply(ctx, security, isDev);

    // Limite do corpo da requisição: relatório do agente pode ser grande (snapshot completo); o resto é pequeno.
    if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        size.MaxRequestBodySize = ctx.Request.Path.StartsWithSegments("/api/agent") ? 16 << 20
            : ctx.Request.Path.StartsWithSegments(InventoryEndpoints.ReportPath) ? InventoryService.MaxBodyBytes : 4 << 20;

    // CSRF: alterações via cookie só da mesma origem (o navegador envia Sec-Fetch-Site/Origin sozinho).
    if (!SameOriginGuard.IsAllowed(ctx.Request))
    {
        ctx.Response.StatusCode = 403;
        await ctx.Response.WriteAsJsonAsync(new { error = "Requisição de outra origem bloqueada." });
        return;
    }
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = StaticCache.CacheControlFor(c.Context.Request.Path.Value ?? "/"),
});
app.UseAuthentication();
// Senha inicial/redefinida: até trocar, a API (fora de /api/auth) recusa a sessão — não depende só da tela.
app.Use(async (ctx, next) =>
{
    if (await PasswordChangeGate.IsBlockedAsync(ctx))
    {
        ctx.Response.StatusCode = 403;
        await ctx.Response.WriteAsJsonAsync(new { error = PasswordChangeGate.Message });
        return;
    }
    await next();
});
app.UseRateLimiter(); // depois da autenticação: a política "outbound" separa por empresa
app.UseAuthorization();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.MapAuth();
app.MapAgentApi();
app.MapInventory();
app.MapPcs();
app.MapReports();
app.MapFirmware();
app.MapRemote();
if (remoteOptions.Enabled && !remoteOptions.IsUsable(out var remoteProblem))
    app.Logger.LogWarning("Acesso remoto desligado: {Problema}", remoteProblem);
app.MapManagement();
app.MapDeviceImport();
app.MapAdmin();
app.MapServers();
app.MapSla();
app.MapMaintenance();
app.MapTraffic();
app.MapWifi();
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
        await ctx.Response.WriteAsync("Ativos TI: frontend não compilado. Rode 'npm run build' na pasta web/.");
        return;
    }
    ctx.Response.ContentType = "text/html; charset=utf-8";
    ctx.Response.Headers.CacheControl = StaticCache.NoCache;
    await ctx.Response.SendFileAsync(index);
});

app.Run();

public partial class Program;

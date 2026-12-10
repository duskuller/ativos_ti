using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Server.Endpoints;

/// <summary>
/// Acesso remoto (MeshCentral por trás). O instalador do PC usa a chave do acesso remoto (X-Remote-Key) e só recebe o
/// agente se o computador estiver cadastrado. Conectar é só para administradores.
/// </summary>
public static class RemoteEndpoints
{
    public const string EnrollPath = "/api/remote/enroll";
    public const string AgentPath = "/api/remote/agent";
    private static readonly HttpClient MeshHttp = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromMinutes(2) };
    private static HttpClient? _meshHttpTrusting;
    private const string NotConfigured = "Acesso remoto não configurado neste servidor.";
    private const string MeshDown = "Acesso remoto indisponível: o serviço de acesso remoto do servidor não respondeu.";
    private static readonly DeviceCategory[] Computers = [DeviceCategory.Desktop, DeviceCategory.Notebook, DeviceCategory.Server];

    public sealed record RemoteSettingsDto(bool PromptUser, bool AllowFiles);
    public sealed record RemoteStatus(bool Enabled, string? Problem, bool Configured, string? KeyPrefix, DateTimeOffset? KeyCreatedAt,
        string ServerUrl, string? MeshUrl, int Installed, int Online, int Computers, int Unlinked, RemoteSettingsDto? Settings);
    public sealed record RemoteSessionView(Guid Id, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, string UserName,
        string DeviceName, Guid? DeviceId, string? PcUser, RemoteSessionResult Result);
    public sealed record RemoteNodeView(Guid Id, string Hostname, string[] Ips, bool Online, string? LoggedUser, DateTimeOffset? LastSeenAt);

    private static Guid Tenant(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(Claims.Tenant)!);

    public static void MapRemote(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<RemoteOptions>();
        var usable = options.IsUsable(out var problem);

        // ---------- Instalador do PC (GPO; sem login, chave no cabeçalho) ----------
        app.MapPost(EnrollPath, async (HttpContext http, AppDb db, RemoteService remote, CancellationToken ct) =>
        {
            var key = http.Request.Headers["X-Remote-Key"].ToString();
            if (string.IsNullOrWhiteSpace(key) || key.Length > 200) return Results.Unauthorized();
            var hash = Keys.Hash(key.Trim());
            var tenantId = await db.Tenants.Where(t => t.RemoteKeyHash == hash).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
            if (tenantId is null) return Results.Unauthorized();
            http.Items[Claims.Tenant] = tenantId.Value;
            if (!usable) return Results.Json(new EnrollResult(false, NotConfigured), statusCode: 503);

            EnrollRequest? req;
            try { req = await http.Request.ReadFromJsonAsync<EnrollRequest>(JsonDefaults.Options, ct); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or BadHttpRequestException)
            { return Results.BadRequest(new { error = "JSON inválido." }); }
            if (req is null) return Results.BadRequest(new { error = "Envio vazio." });
            if (InventoryService.ValidateHost(req.Hostname) is { } err) return Results.BadRequest(new { error = err });
            req = req with { Ips = req.Ips?.Where(i => i is { Length: > 0 and <= 45 }).Take(32).ToArray() };
            try { return Results.Ok(await remote.EnrollAsync(db, tenantId.Value, req, ct)); }
            catch (MeshUnavailableException) { return Results.Json(new EnrollResult(false, MeshDown), statusCode: 503); }
        }).RequireRateLimiting("collector");

        // Download do agente pelo próprio Ativos TI: o PC confia neste endereço; o MeshCentral usa certificado próprio.
        // Revalida a chave e o cadastro antes de entregar o executável (já com o grupo da empresa embutido).
        app.MapPost(AgentPath, async (HttpContext http, AppDb db, RemoteService remote, CancellationToken ct) =>
        {
            var key = http.Request.Headers["X-Remote-Key"].ToString();
            if (string.IsNullOrWhiteSpace(key) || key.Length > 200) return Results.Unauthorized();
            var hash = Keys.Hash(key.Trim());
            var tenantId = await db.Tenants.Where(t => t.RemoteKeyHash == hash).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
            if (tenantId is null) return Results.Unauthorized();
            http.Items[Claims.Tenant] = tenantId.Value;
            if (!usable) return Results.Json(new EnrollResult(false, NotConfigured), statusCode: 503);
            EnrollRequest? req;
            try { req = await http.Request.ReadFromJsonAsync<EnrollRequest>(JsonDefaults.Options, ct); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or BadHttpRequestException)
            { return Results.BadRequest(new { error = "JSON inválido." }); }
            if (req is null || InventoryService.ValidateHost(req.Hostname) is not null) return Results.BadRequest(new { error = "Computador inválido." });
            req = req with { Ips = req.Ips?.Where(i => i is { Length: > 0 and <= 45 }).Take(32).ToArray() };
            try
            {
                var r = await remote.EnrollAsync(db, tenantId.Value, req, ct);
                if (!r.Install || r.AgentUrl is null) return Results.Json(r, statusCode: 403);
                var internalBase = options.InternalUrl.Replace("wss://", "https://").Replace("ws://", "http://").TrimEnd('/');
                var path = new Uri(r.AgentUrl).PathAndQuery;
                var client = options.TrustAnyCertificate
                    ? _meshHttpTrusting ??= new HttpClient(new SocketsHttpHandler
                    {
                        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                        SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true },
                    }) { Timeout = TimeSpan.FromMinutes(2) }
                    : MeshHttp;
                var resp = await client.GetAsync(internalBase + path, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!resp.IsSuccessStatusCode) return Results.Json(new EnrollResult(false, MeshDown), statusCode: 503);
                http.Response.RegisterForDispose(resp);
                return Results.Stream(await resp.Content.ReadAsStreamAsync(ct), "application/octet-stream", "AtivosTI-AcessoRemoto.exe");
            }
            catch (Exception e) when (e is MeshUnavailableException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            { return Results.Json(new EnrollResult(false, MeshDown), statusCode: 503); }
        }).RequireRateLimiting("collector");

        var admin = app.MapGroup("/api/remote").RequireAuthorization("admin");

        admin.MapGet("", async (AppDb db, ClaimsPrincipal u, HttpContext http, IConfiguration config) =>
        {
            var t = await db.Tenants.AsNoTracking().FirstAsync(x => x.Id == Tenant(u));
            var serverUrl = string.IsNullOrWhiteSpace(config["App:PublicUrl"])
                ? $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}" : config["App:PublicUrl"]!.TrimEnd('/');
            if (!usable)
                return new RemoteStatus(false, problem, false, null, null, serverUrl, null, 0, 0, 0, 0, null);
            var settings = await RemoteService.SettingsAsync(db, t.Id, default);
            var nodes = db.RemoteNodes.AsNoTracking();
            return new RemoteStatus(true, RemoteStatusPoller.LastProblem, t.RemoteKeyHash is not null, t.RemoteKeyPrefix,
                t.RemoteKeyCreatedAt, serverUrl, options.PublicUrl,
                await nodes.Where(n => n.DeviceId != null).Select(n => n.DeviceId).Distinct().CountAsync(),
                await nodes.Where(n => n.DeviceId != null && n.Online).Select(n => n.DeviceId).Distinct().CountAsync(),
                await db.Devices.CountAsync(d => Computers.Contains(d.Category)),
                await nodes.CountAsync(n => n.DeviceId == null),
                new RemoteSettingsDto(settings.PromptUser, settings.AllowFiles));
        });

        // Daqui para baixo só com o MeshCentral configurado.
        var on = admin.MapGroup("").AddEndpointFilter(async (ctx, next) =>
            usable ? await next(ctx) : Results.NotFound(new { error = NotConfigured }));

        on.MapPost("/key", async (AppDb db, ClaimsPrincipal u) =>
        {
            var t = await db.Tenants.FirstAsync(x => x.Id == Tenant(u));
            var key = Keys.NewRemoteKey();
            t.RemoteKeyHash = Keys.Hash(key);
            t.RemoteKeyPrefix = key[..8];
            t.RemoteKeyCreatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(new { key });
        });

        on.MapPut("/settings", async (RemoteSettingsDto body, AppDb db, ClaimsPrincipal u, RemoteService remote, CancellationToken ct) =>
        {
            try
            {
                await remote.ApplySettingsAsync(db, Tenant(u), body.PromptUser, body.AllowFiles, ct);
                return Results.Ok(new { warning = (string?)null });
            }
            catch (MeshUnavailableException)
            {
                // As regras ficam salvas; o consentimento vale no próximo salvar e os direitos no próximo Conectar.
                return Results.Ok(new { warning = "Regras salvas, mas o serviço de acesso remoto não respondeu. Salve de novo quando ele voltar." });
            }
        });

        on.MapPost("/devices/{id:guid}/session", async (Guid id, AppDb db, ClaimsPrincipal u, RemoteService remote, ILogger<RemoteService> log, CancellationToken ct) =>
        {
            if (!Guid.TryParse(u.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Forbid();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId, ct);
            if (user is null || user.Role != UserRole.Admin) return Results.Forbid();
            try { return Results.Ok(new { url = await remote.StartSessionAsync(db, Tenant(u), user, id, DateTimeOffset.UtcNow, ct) }); }
            catch (RemoteException e) { return Results.Conflict(new { error = e.Message }); }
            catch (MeshUnavailableException e)
            {
                log.LogWarning(e, "Acesso remoto: falha ao abrir sessão: {Motivo}", e.Message);
                return Results.Json(new { error = MeshDown }, statusCode: 503);
            }
        });

        on.MapGet("/sessions", async (int? take, AppDb db) =>
            await db.RemoteSessions.AsNoTracking().OrderByDescending(s => s.StartedAt).Take(Math.Clamp(take ?? 100, 1, 500))
                .Select(s => new RemoteSessionView(s.Id, s.StartedAt, s.EndedAt, s.UserName, s.DeviceName, s.DeviceId, s.PcUser, s.Result))
                .ToListAsync());

        on.MapGet("/unlinked", async (AppDb db) =>
            await db.RemoteNodes.AsNoTracking().Where(n => n.DeviceId == null).OrderBy(n => n.Hostname)
                .Select(n => new RemoteNodeView(n.Id, n.Hostname, n.Ips, n.Online, n.LoggedUser, n.LastSeenAt)).ToListAsync());
    }
}

using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Server.Endpoints;

/// <summary>Usuários, login pelo AD, logotipo, varredura de rede e atalhos de equipamentos.</summary>
public static class AdminEndpoints
{
    public sealed record UserInput(string Name, string Email, UserRole Role, string? Password, bool Active = true);
    public sealed record UserUpdate(string Name, UserRole Role, bool Active);
    public sealed record PasswordReset(string Password);
    public sealed record DirectoryInput(bool Enabled, string Host, int Port, bool UseSsl, string Domain, string? NetbiosName,
        string? BaseDn, string? AdminGroup, string? ViewerGroup);
    public sealed record DirectoryTestInput(string Username, string Password);
    public sealed record EnabledInput(bool Enabled);
    /// <summary>Password: só escrita; vazio mantém a atual. Host vazio = usar o servidor do appsettings.</summary>
    /// <summary>Security: StartTls (587) | SslOnConnect (465) | None (sem criptografia). Ausente = deduz de UseStartTls (antigo) e da porta.</summary>
    public sealed record EmailSettingsInput(string? Host, int Port, string? User, string? Password, string? From,
        bool UseStartTls = true, SmtpSecurity? Security = null);
    public sealed record EmailTestInput(string To);
    public sealed record ScanInput(Guid SiteId, string Target);
    public sealed record BulkDevice(string Ip, string Name, DeviceCategory Category, Guid? GroupId, string? Sector);
    public sealed record BulkInput(Guid SiteId, IReadOnlyList<BulkDevice> Devices);

    public const int MaxLogoBytes = 512 * 1024;
    private static readonly string[] LogoTypes = ["image/png", "image/jpeg", "image/webp"];

    private static Guid Tenant(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(Claims.Tenant)!);
    private static Guid? UserId(ClaimsPrincipal u) => Guid.TryParse(u.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    private static IResult Problem(string m) => Results.BadRequest(new { error = m });

    public const string LastAdminMessage = "É preciso manter pelo menos um administrador ativo.";
    public const string LastLocalAdminMessage =
        "É preciso manter pelo menos um administrador local ativo (para entrar se o AD estiver fora).";

    /// <summary>
    /// Chamado quando <paramref name="user"/> deixaria de ser administrador ativo (rebaixado, desativado ou excluído).
    /// Regras: sempre sobra um admin ativo; e, se ele é LOCAL, sobra outro admin local ativo — sem isso, com o AD fora
    /// do ar ninguém consegue entrar para administrar. Usuários do AD não contam para a segunda regra.
    /// </summary>
    internal static async Task<string?> AdminRemovalProblemAsync(AppDb db, User user)
    {
        if (!await db.Users.AnyAsync(x => x.Id != user.Id && x.Role == UserRole.Admin && x.Active)) return LastAdminMessage;
        if (user.Source == UserSource.Local &&
            !await db.Users.AnyAsync(x => x.Id != user.Id && x.Role == UserRole.Admin && x.Active && x.Source == UserSource.Local))
            return LastLocalAdminMessage;
        return null;
    }

    public static void MapAdmin(this WebApplication app)
    {
        var admin = app.MapGroup("/api").RequireAuthorization("admin");

        // ---------- Usuários ----------
        admin.MapGet("/users", async (AppDb db, ClaimsPrincipal u) =>
        {
            var me = UserId(u);
            return (await db.Users.AsNoTracking().OrderBy(x => x.Name).ToListAsync()).Select(x => new
            {
                x.Id, x.Name, x.Email, x.Role, x.Source, x.Username, x.Active, x.LastLoginAt, x.MustChangePassword,
                IsMe = x.Id == me,
            });
        });

        admin.MapPost("/users", async (UserInput input, AppDb db, ClaimsPrincipal u) =>
        {
            var email = (input.Email ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(input.Name)) return Problem("Informe o nome.");
            if (!Enum.IsDefined(input.Role)) return Problem("Perfil inválido.");
            if (!MimeKit.MailboxAddress.TryParse(email, out _) || !email.Contains('@')) return Problem("Informe um e-mail válido.");
            if (await db.Users.IgnoreQueryFilters().AnyAsync(x => x.Email == email)) return Problem("Já existe um usuário com esse e-mail.");
            if (PasswordRules.Validate(input.Password, email) is { } pw) return Problem(pw);
            var user = new User
            {
                TenantId = Tenant(u), Name = input.Name.Trim(), Email = email, Role = input.Role, Active = input.Active,
                Source = UserSource.Local, MustChangePassword = true,
            };
            user.PasswordHash = new PasswordHasher<User>().HashPassword(user, input.Password!);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            return Results.Ok(new { user.Id, user.Name, user.Email, user.Role, user.Source, user.Active });
        });

        admin.MapPut("/users/{id:guid}", async (Guid id, UserUpdate input, AppDb db, ClaimsPrincipal u) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id);
            if (user is null) return Results.NotFound();
            if (string.IsNullOrWhiteSpace(input.Name)) return Problem("Informe o nome.");
            if (!Enum.IsDefined(input.Role)) return Problem("Perfil inválido.");
            var losingAdmin = user.Role == UserRole.Admin && user.Active && (input.Role != UserRole.Admin || !input.Active);
            if (losingAdmin && user.Id == UserId(u)) return Problem("Você não pode tirar o seu próprio acesso de administrador.");
            if (losingAdmin && await AdminRemovalProblemAsync(db, user) is { } adminErr) return Problem(adminErr);
            if (user.Role != input.Role || user.Active != input.Active) user.SecurityStamp = Guid.NewGuid().ToString("N");
            user.Name = input.Name.Trim();
            user.Role = input.Role;
            user.Active = input.Active;
            await db.SaveChangesAsync();
            return Results.Ok(new { user.Id, user.Name, user.Email, user.Role, user.Source, user.Active });
        });

        admin.MapPost("/users/{id:guid}/password", async (Guid id, PasswordReset input, AppDb db) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id);
            if (user is null) return Results.NotFound();
            if (user.Source == UserSource.Directory) return Problem("Usuários do AD usam a senha da rede da empresa.");
            if (PasswordRules.Validate(input.Password, user.Email) is { } pw) return Problem(pw);
            user.PasswordHash = new PasswordHasher<User>().HashPassword(user, input.Password);
            user.MustChangePassword = true;
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        admin.MapDelete("/users/{id:guid}", async (Guid id, AppDb db, ClaimsPrincipal u) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id);
            if (user is null) return Results.NotFound();
            if (user.Id == UserId(u)) return Problem("Você não pode excluir o seu próprio usuário.");
            if (user.Role == UserRole.Admin && user.Active && await AdminRemovalProblemAsync(db, user) is { } adminErr)
                return Problem(adminErr);
            db.Users.Remove(user);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // ---------- Active Directory ----------
        admin.MapGet("/settings/directory", async (AppDb db) =>
        {
            var d = await db.DirectorySettings.AsNoTracking().FirstOrDefaultAsync() ?? new DirectorySettings();
            return Results.Ok(new
            {
                d.Enabled, d.Host, d.Port, d.UseSsl, d.Domain, d.NetbiosName, d.BaseDn, d.AdminGroup, d.ViewerGroup,
                EffectiveBaseDn = string.IsNullOrWhiteSpace(d.Domain) ? null : DirectoryRules.BaseDnOf(d),
                // Sem LDAPS a senha dos usuários vai em texto puro até o AD: a tela mostra um aviso.
                Insecure = !d.UseSsl,
            });
        });

        admin.MapPut("/settings/directory", async (DirectoryInput input, AppDb db, ClaimsPrincipal u, ILoggerFactory logs) =>
        {
            if (ValidateDirectory(input) is { } err) return Problem(err);
            var d = await db.DirectorySettings.FirstOrDefaultAsync();
            if (d is null) { d = new DirectorySettings { TenantId = Tenant(u) }; db.DirectorySettings.Add(d); }
            Apply(d, input);
            // O login escolhe o AD pelo domínio digitado (joao@empresa.local, EMPRESA\joao). Com várias empresas no
            // mesmo servidor (SaaS), um domínio já usado por outra empresa desviaria logins e senhas para o AD errado.
            if (d.Enabled && await DirectoryDomainTakenAsync(db, d))
                return Problem("Esse domínio do AD já está em uso por outra empresa neste servidor.");
            await db.SaveChangesAsync();
            if (d.Enabled && !d.UseSsl)
                logs.CreateLogger("AtivosTI.ActiveDirectory").LogWarning(
                    "Login pelo AD configurado SEM LDAPS ({Host}:{Port}): as senhas dos usuários trafegam sem criptografia até o AD. " +
                    "Use LDAPS (porta 636).", d.Host, d.Port);
            return Results.NoContent();
        });

        // Testa a configuração (ainda não salva) com um usuário e senha reais do AD.
        admin.MapPost("/settings/directory/test", async (DirectoryTestBody body, IDirectoryAuthenticator directory, CancellationToken ct) =>
        {
            if (ValidateDirectory(body.Settings) is { } err) return Results.Ok(new { ok = false, message = err });
            var d = new DirectorySettings();
            Apply(d, body.Settings);
            var r = await directory.AuthenticateAsync(d, body.Username, body.Password, ct);
            return r.Result switch
            {
                DirectoryResult.Ok => Results.Ok(new
                {
                    ok = true,
                    message = $"Conectado como {r.User!.DisplayName}. Perfil: " +
                              (DirectoryRules.RoleFor(d, r.User.Groups) switch
                              {
                                  UserRole.Admin => "Administrador",
                                  UserRole.Viewer => "Visualização",
                                  _ => "sem acesso (não está nos grupos liberados)",
                              }),
                    groups = r.User.Groups.Take(30),
                }),
                DirectoryResult.InvalidCredentials => Results.Ok(new { ok = false, message = "Usuário ou senha do AD incorretos." }),
                _ => Results.Ok(new { ok = false, message = r.Message ?? "Falha ao consultar o AD." }),
            };
        }).RequireRateLimiting("outbound");

        // ---------- Servidor de e-mail (SMTP) ----------
        admin.MapGet("/settings/email", async (AppDb db, ClaimsPrincipal u, IConfiguration config) =>
        {
            var t = await db.Tenants.AsNoTracking().FirstAsync(x => x.Id == Tenant(u));
            var fallback = !string.IsNullOrWhiteSpace(config["Smtp:Host"]);
            return Results.Ok(new
            {
                host = t.SmtpHost, port = t.SmtpPort, user = t.SmtpUser, from = t.SmtpFrom,
                security = SmtpRules.Effective(t.SmtpSecurity, t.SmtpUseStartTls, t.SmtpPort),
                insecure = !string.IsNullOrWhiteSpace(t.SmtpHost) &&
                           SmtpRules.Effective(t.SmtpSecurity, t.SmtpUseStartTls, t.SmtpPort) == SmtpSecurity.None,
                hasPassword = t.SmtpPasswordProtected is not null,
                usingServerDefault = string.IsNullOrWhiteSpace(t.SmtpHost) && fallback,
            });
        });

        admin.MapPut("/settings/email", async (EmailSettingsInput input, AppDb db, ClaimsPrincipal u, SecretBox secrets) =>
        {
            var host = input.Host?.Trim();
            if (!string.IsNullOrEmpty(host) && !HostValidation.IsValidTarget(host)) return Problem("Servidor de e-mail inválido (ex.: smtp.office365.com).");
            if (input.Port is < 1 or > 65535) return Problem("Porta inválida (587 ou 465).");
            if (input.Security is { } sec0 && !Enum.IsDefined(sec0)) return Problem("Criptografia inválida.");
            var from = input.From?.Trim();
            if (!string.IsNullOrEmpty(from) && (!MimeKit.MailboxAddress.TryParse(from, out _) || !from.Contains('@'))) return Problem("Remetente inválido.");
            var t = await db.Tenants.FirstAsync(x => x.Id == Tenant(u));
            t.SmtpHost = string.IsNullOrEmpty(host) ? null : host;
            t.SmtpPort = input.Port;
            t.SmtpUser = string.IsNullOrWhiteSpace(input.User) ? null : input.User.Trim();
            t.SmtpFrom = string.IsNullOrEmpty(from) ? null : from;
            var security = SmtpRules.Effective(input.Security, input.UseStartTls, input.Port);
            t.SmtpSecurity = security;
            t.SmtpUseStartTls = security == SmtpSecurity.StartTls; // coluna antiga, mantida coerente
            if (!string.IsNullOrEmpty(input.Password)) t.SmtpPasswordProtected = secrets.Protect(input.Password);
            if (t.SmtpHost is null) t.SmtpPasswordProtected = null;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        admin.MapPost("/settings/email/test", async (EmailTestInput input, ClaimsPrincipal u, EmailSender email, CancellationToken ct) =>
        {
            var to = (input.To ?? "").Trim();
            if (!MimeKit.MailboxAddress.TryParse(to, out _) || !to.Contains('@')) return Results.Ok(new { ok = false, error = "Informe um e-mail válido." });
            var evt = new NotifyEvent(Tenant(u), NotifyKind.LinkUp, "Teste", "Teste de e-mail do Ativos TI",
                "Se você está lendo isto, o servidor de e-mail está configurado corretamente.", DateTimeOffset.UtcNow);
            try
            {
                await email.SendWithAsync(await email.ResolveAsync(Tenant(u), ct), to, new OutgoingMessage("✅ Teste de e-mail do Ativos TI", [evt]), ct);
                return Results.Ok(new { ok = true, error = (string?)null });
            }
            catch (Exception ex) { return Results.Ok(new { ok = false, error = (string?)ex.Message }); }
        }).RequireRateLimiting("emailtest");

        // ---------- Logotipo ----------
        admin.MapPost("/settings/logo", async (HttpRequest req, AppDb db, ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            if (!req.HasFormContentType) return Problem("Envie a imagem do logotipo.");
            var form = await req.ReadFormAsync();
            var file = form.Files.FirstOrDefault();
            if (file is null || file.Length == 0) return Problem("Envie a imagem do logotipo.");
            if (file.Length > MaxLogoBytes) return Problem("A imagem deve ter no máximo 512 KB.");
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            var bytes = ms.ToArray();
            var type = SniffImage(bytes);
            if (type is null) return Problem("Use uma imagem PNG, JPG ou WebP.");
            var t = await db.Tenants.FirstAsync(x => x.Id == Tenant(u));
            t.LogoBytes = bytes;
            t.LogoContentType = type;
            t.LogoUpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            b.RequestUpdate(t.Id);
            return Results.Ok(new { logoVersion = t.LogoUpdatedAt!.Value.ToUnixTimeSeconds() });
        }).DisableAntiforgery();

        admin.MapDelete("/settings/logo", async (AppDb db, ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            var t = await db.Tenants.FirstAsync(x => x.Id == Tenant(u));
            (t.LogoBytes, t.LogoContentType, t.LogoUpdatedAt) = (null, null, null);
            await db.SaveChangesAsync();
            b.RequestUpdate(t.Id);
            return Results.NoContent();
        });

        // Nome e logo da empresa: público para a tela de login (só quando há uma única empresa) e para quem está logado.
        // hideSourceLink: na instalação do IIS da empresa o link "código-fonte" não aparece (pedido do dono).
        app.MapGet("/api/branding", async (AppDb db, ClaimsPrincipal u, LicenseState lic) =>
        {
            var t = await BrandingTenantAsync(db, u);
            return t is null ? Results.Ok(new { name = (string?)null, logoVersion = (long?)null, hideSourceLink = lic.Enforced })
                : Results.Ok(new { name = t.Name, logoVersion = t.LogoUpdatedAt?.ToUnixTimeSeconds(), hideSourceLink = lic.Enforced });
        });

        app.MapGet("/api/branding/logo", async (AppDb db, ClaimsPrincipal u, HttpContext http) =>
        {
            var t = await BrandingTenantAsync(db, u);
            if (t?.LogoBytes is null) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=300";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(t.LogoBytes, t.LogoContentType ?? "image/png");
        });

        // ---------- Equipamentos: liga/desliga e adicionar vários ----------
        admin.MapPatch("/devices/{id:guid}/enabled", async (Guid id, EnabledInput input, AppDb db, StatusBroadcaster b) =>
        {
            var d = await db.Devices.FirstOrDefaultAsync(x => x.Id == id);
            if (d is null) return Results.NotFound();
            d.Enabled = input.Enabled;
            await db.SaveChangesAsync();
            await SlaCancellation.CancelOrphansAsync(db, d.TenantId, DateTimeOffset.UtcNow); // desativado: incidente aberto cancelado
            b.RequestUpdate(d.TenantId);
            return Results.Ok(new { d.Id, d.Enabled });
        });

        admin.MapPost("/devices/bulk", async (BulkInput input, AppDb db, ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            var tenantId = Tenant(u);
            if (!await db.Sites.AnyAsync(s => s.Id == input.SiteId)) return Problem("Filial não encontrada.");
            if ((input.Devices?.Count ?? 0) is 0 or > 1024) return Problem("Selecione de 1 a 1024 equipamentos.");
            var existing = (await db.Devices.Where(d => d.SiteId == input.SiteId).Select(d => d.Ip).ToListAsync()).ToHashSet();
            var groups = (await db.DeviceGroups.Select(g => g.Id).ToListAsync()).ToHashSet();
            int created = 0, skipped = 0;
            foreach (var x in input.Devices!)
            {
                var ip = (x.Ip ?? "").Trim();
                if (!HostValidation.IsValidTarget(ip) || existing.Contains(ip)) { skipped++; continue; }
                db.Devices.Add(new Device
                {
                    TenantId = tenantId, SiteId = input.SiteId, Ip = ip,
                    Name = string.IsNullOrWhiteSpace(x.Name) ? ip : x.Name.Trim()[..Math.Min(x.Name.Trim().Length, 120)],
                    Category = x.Category, Sector = string.IsNullOrWhiteSpace(x.Sector) ? null : x.Sector.Trim(),
                    GroupId = x.GroupId is { } g && groups.Contains(g) ? g : null,
                    TcpPort = CategoryInfo.DefaultTcpPort(x.Category),
                    SnmpEnabled = x.Category is DeviceCategory.Printer or DeviceCategory.Switch,
                    SnmpCommunity = x.Category is DeviceCategory.Printer or DeviceCategory.Switch ? "public" : null,
                });
                existing.Add(ip);
                created++;
            }
            await db.SaveChangesAsync();
            b.RequestUpdate(tenantId);
            return Results.Ok(new { created, skipped });
        });

        // ---------- Varredura de rede (executada pelo agente) ----------
        admin.MapPost("/scans", async (ScanInput input, AppDb db, ClaimsPrincipal u) =>
        {
            var tenantId = Tenant(u);
            if (!await db.Sites.AnyAsync(s => s.Id == input.SiteId)) return Problem("Filial não encontrada.");
            if (!Discovery.TryExpand(input.Target, out var ips, out var err)) return Problem(err!);
            var now = DateTimeOffset.UtcNow;
            if (!await db.Agents.AnyAsync(a => a.LastSeen != null && a.LastSeen > now - DashboardBuilder.AgentOfflineAfter))
                return Problem("Nenhum agente online. A varredura é feita pelo agente instalado na rede.");
            if (await db.ScanJobs.CountAsync(j => j.Status == ScanStatus.Pending || j.Status == ScanStatus.Running) >= 3)
                return Problem("Já há varreduras em andamento. Aguarde terminar.");
            var job = new ScanJob
            {
                TenantId = tenantId, SiteId = input.SiteId, Target = input.Target.Trim(), Total = ips.Count, RequestedBy = UserId(u),
            };
            db.ScanJobs.Add(job);
            await db.SaveChangesAsync();
            return Results.Ok(await ScanViewAsync(db, job));
        }).RequireRateLimiting("outbound");

        admin.MapGet("/scans/{id:guid}", async (Guid id, AppDb db) =>
        {
            var job = await db.ScanJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id);
            return job is null ? Results.NotFound() : Results.Ok(await ScanViewAsync(db, job));
        });

        admin.MapGet("/scans", async (AppDb db) =>
            (await db.ScanJobs.AsNoTracking().OrderByDescending(j => j.CreatedAt).Take(20).ToListAsync())
            .Select(j => new { j.Id, j.SiteId, j.Target, j.Status, j.Scanned, j.Total, j.CreatedAt, j.FinishedAt, j.Error }));
    }

    public sealed record DirectoryTestBody(DirectoryInput Settings, string Username, string Password);

    /// <summary>Varredura com os resultados e a marcação dos IPs que já estão cadastrados na filial.</summary>
    private static async Task<object> ScanViewAsync(AppDb db, ScanJob job)
    {
        var raw = job.ResultsJson is null ? [] : JsonSerializer.Deserialize<List<DiscoveredHost>>(job.ResultsJson, JsonDefaults.Options) ?? [];
        // O tipo é recalculado aqui (e não só no agente): regras novas valem mesmo com agentes antigos, e portas que o
        // firewall responde por todos os IPs (SIP ALG na 5060) só aparecem olhando a varredura inteira.
        var intercepted = Discovery.InterceptedPorts(raw.Select(h => (IReadOnlyCollection<int>)(h.OpenPorts ?? [])));
        // IPs que não responderam ao ping e só "existem" pela porta do firewall: escondidos (agentes 1.1.4+ informam o ping).
        var phantoms = raw.Count(h => Discovery.IsFirewallPhantom(h, intercepted));
        var hosts = raw.Where(h => !Discovery.IsFirewallPhantom(h, intercepted)).Select(h => h with
        {
            SuggestedCategory = Discovery.Suggest(h.OpenPorts ?? [], h.SnmpSysDescr, h.Hostname ?? h.SnmpSysName, intercepted),
        }).ToList();
        var known = (await db.Devices.Where(d => d.SiteId == job.SiteId).Select(d => new { d.Ip, d.Name }).ToListAsync())
            .GroupBy(d => d.Ip).ToDictionary(g => g.Key, g => g.First().Name);
        // Equipamentos sem resposta somem muito rápido; mostra em ordem de IP.
        var ordered = hosts.OrderBy(h => System.Net.IPAddress.TryParse(h.Ip, out var a) ? BitConverter.ToUInt32(a.GetAddressBytes().Reverse().ToArray()) : 0);
        return new
        {
            job.Id, job.SiteId, job.Target, job.Status, job.Scanned, job.Total, job.Error, job.CreatedAt, job.StartedAt, job.FinishedAt,
            InterceptedPorts = intercepted.Order().ToList(),
            HiddenPhantoms = phantoms,
            Hosts = ordered.Select(h => new
            {
                h.Ip, h.Hostname, h.LatencyMs, h.OpenPorts, h.SnmpSysName, h.SnmpSysDescr, h.SuggestedCategory,
                SuggestedName = SuggestName(h),
                ExistingName = known.GetValueOrDefault(h.Ip),
            }),
        };
    }

    internal static string SuggestName(DiscoveredHost h)
    {
        var host = (h.SnmpSysName ?? h.Hostname)?.Split('.')[0];
        if (!string.IsNullOrWhiteSpace(host)) return host!.Length > 60 ? host[..60] : host;
        var label = CategoryInfo.Label(h.SuggestedCategory);
        var singular = label.EndsWith("es") && label is "Switches" ? "Switch" : label.TrimEnd('s');
        return h.SuggestedCategory == DeviceCategory.Other ? h.Ip : $"{singular} {h.Ip.Split('.')[^1]}";
    }

    private static async Task<Tenant?> BrandingTenantAsync(AppDb db, ClaimsPrincipal u)
    {
        if (Guid.TryParse(u.FindFirstValue(Claims.Tenant), out var tid))
            return await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tid);
        var tenants = await db.Tenants.AsNoTracking().Take(2).ToListAsync();
        return tenants.Count == 1 ? tenants[0] : null; // SaaS com várias empresas: sem marca na tela de login
    }

    /// <summary>Confere pelos primeiros bytes que é mesmo uma imagem (não confia no tipo enviado).</summary>
    internal static string? SniffImage(byte[] b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P')
            return "image/webp";
        return null;
    }

    /// <summary>Outra empresa já usa este domínio (DNS ou NetBIOS) num AD ativo? Busca sem filtro só para comparar.</summary>
    internal static async Task<bool> DirectoryDomainTakenAsync(AppDb db, DirectorySettings mine)
    {
        var others = await db.DirectorySettings.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId != mine.TenantId && x.Enabled).ToListAsync();
        return others.Any(o => DirectoryRules.Matches(o, mine.Domain) ||
                               (mine.NetbiosName is { } nb && DirectoryRules.Matches(o, nb)));
    }

    private static string? ValidateDirectory(DirectoryInput i)
    {
        if (!i.Enabled && string.IsNullOrWhiteSpace(i.Host)) return null;
        if (string.IsNullOrWhiteSpace(i.Host) || !HostValidation.IsValidTarget(i.Host.Trim())) return "Informe o servidor do AD (ex.: dc01.empresa.local).";
        if (i.Port is < 1 or > 65535) return "Porta inválida (389 ou 636).";
        if (string.IsNullOrWhiteSpace(i.Domain) || !i.Domain.Contains('.')) return "Informe o domínio (ex.: empresa.local).";
        if (i.Enabled && string.IsNullOrWhiteSpace(i.AdminGroup)) return "Informe o grupo do AD dos administradores.";
        return null;
    }

    private static void Apply(DirectorySettings d, DirectoryInput i)
    {
        d.Enabled = i.Enabled;
        d.Host = (i.Host ?? "").Trim();
        d.Port = i.Port;
        d.UseSsl = i.UseSsl;
        d.Domain = (i.Domain ?? "").Trim().ToLowerInvariant();
        d.NetbiosName = string.IsNullOrWhiteSpace(i.NetbiosName) ? null : i.NetbiosName.Trim().ToUpperInvariant();
        d.BaseDn = string.IsNullOrWhiteSpace(i.BaseDn) ? null : i.BaseDn.Trim();
        d.AdminGroup = string.IsNullOrWhiteSpace(i.AdminGroup) ? null : i.AdminGroup.Trim();
        d.ViewerGroup = string.IsNullOrWhiteSpace(i.ViewerGroup) ? null : i.ViewerGroup.Trim();
        d.UpdatedAt = DateTimeOffset.UtcNow;
    }
}

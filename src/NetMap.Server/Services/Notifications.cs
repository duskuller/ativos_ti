using Microsoft.AspNetCore.DataProtection;
using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Threading.Channels;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

public enum NotifyKind { LinkDown, LinkUp, DeviceDown, DeviceUp, AgentOffline, AgentOnline, DeviceDegraded, DiskFull, DiskOk, Expiring, LinkFull, LinkFullOk }

/// <summary>Nível do problema. Cada canal escolhe quais níveis recebe.</summary>
public enum AlertLevel
{
    /// <summary>Link de filial fora, equipamento marcado como crítico fora, monitoramento parado.</summary>
    Critical = 0,
    /// <summary>Qualquer outro equipamento fora.</summary>
    High = 1,
    /// <summary>Problema leve: impressora sem papel/toner, link lento ou com perda.</summary>
    Warning = 2,
}

public sealed record NotifyEvent(Guid TenantId, NotifyKind Kind, string SiteName, string Title, string Detail, DateTimeOffset At,
    string? Subject = null, Guid? SiteId = null, AlertLevel Level = AlertLevel.Critical)
{
    public bool IsBad => Kind is NotifyKind.LinkDown or NotifyKind.DeviceDown or NotifyKind.AgentOffline or NotifyKind.DeviceDegraded
        or NotifyKind.DiskFull or NotifyKind.Expiring or NotifyKind.LinkFull;
    public bool IsRecovery => !IsBad;

    /// <summary>O canal recebe este aviso? (nível escolhido e, para "voltou", se aceita normalizações)</summary>
    public bool WantedBy(NotificationChannel ch) =>
        (ch.Levels ?? []).Contains(Level.ToString()) && (!IsRecovery || ch.NotifyRecovery);

    public string Icon => IsRecovery ? "✅" : Level switch { AlertLevel.Critical => "🔴", AlertLevel.High => "🟠", _ => "🟡" };
}

public sealed class NotificationQueue
{
    private readonly Channel<NotifyEvent> _channel = Channel.CreateUnbounded<NotifyEvent>();
    public void Enqueue(NotifyEvent e) => _channel.Writer.TryWrite(e);
    public ChannelReader<NotifyEvent> Reader => _channel.Reader;
}

public sealed record OutgoingMessage(string Subject, IReadOnlyList<NotifyEvent> Events);

public interface INotificationSender
{
    ChannelType Type { get; }
    Task SendAsync(NotificationChannel channel, OutgoingMessage message, CancellationToken ct);
}

/// <summary>
/// Agrupa avisos por empresa numa janela curta (padrão 20 s) e envia uma única mensagem
/// por canal, evitando enxurrada quando várias coisas caem juntas.
/// </summary>
public sealed class NotificationDispatcher(
    NotificationQueue queue,
    IServiceScopeFactory scopes,
    IEnumerable<INotificationSender> senders,
    IConfiguration config,
    ILogger<NotificationDispatcher> log) : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, List<NotifyEvent>> _buffers = new();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var window = TimeSpan.FromSeconds(config.GetValue("Notifications:GroupingSeconds", 20));
        await foreach (var e in queue.Reader.ReadAllAsync(ct))
        {
            var isNew = false;
            var list = _buffers.GetOrAdd(e.TenantId, _ => { isNew = true; return []; });
            lock (list) list.Add(e);
            if (isNew) _ = FlushLaterAsync(e.TenantId, window, ct);
        }
    }

    private async Task FlushLaterAsync(Guid tenantId, TimeSpan window, CancellationToken ct)
    {
        try { await Task.Delay(window, ct); } catch (OperationCanceledException) { return; }
        if (!_buffers.TryRemove(tenantId, out var list)) return;
        List<NotifyEvent> events;
        lock (list) events = Collapse(list);
        if (events.Count == 0) return;

        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var channels = await db.Channels.AsNoTracking()
                .Where(c => c.TenantId == tenantId && c.Enabled).ToListAsync(ct);
            foreach (var ch in channels)
            {
                var sender = senders.FirstOrDefault(s => s.Type == ch.Type);
                if (sender is null) continue;
                // Cada canal recebe só os níveis que escolheu.
                var mine = events.Where(e => e.WantedBy(ch)).ToList();
                if (mine.Count == 0) continue;
                var msg = new OutgoingMessage(BuildSubject(mine), mine);
                try { await sender.SendAsync(ch, msg, ct); }
                catch (Exception ex) { log.LogWarning(ex, "Falha ao enviar aviso pelo canal {Canal}", ch.Name); }
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Falha ao processar avisos");
        }
    }

    /// <summary>Se algo caiu e voltou dentro da mesma janela, mantém só o último evento por assunto.</summary>
    // A filial pode ser renomeada no meio de uma queda: agrupa pelo Id quando houver.
    private static string SiteKey(NotifyEvent e) => e.SiteId?.ToString() ?? e.SiteName;

    internal static List<NotifyEvent> Collapse(List<NotifyEvent> events)
    {
        // Mesmo assunto (unidade, equipamento ou agente): fica só o último estado.
        static string Key(NotifyEvent e) => e.Kind switch
        {
            NotifyKind.LinkDown or NotifyKind.LinkUp => "link:" + SiteKey(e),
            NotifyKind.AgentOffline or NotifyKind.AgentOnline => "agent",
            _ => "dev:" + e.Subject,
        };
        var latest = events.GroupBy(Key).Select(g => g.Last()).ToList();
        // Se o link da unidade caiu/voltou, os avisos de equipamentos dela são redundantes.
        var linkSites = latest.Where(e => e.Kind is NotifyKind.LinkDown or NotifyKind.LinkUp)
            .Select(SiteKey).ToHashSet();
        return latest
            .Where(e => e.Kind is not (NotifyKind.DeviceDown or NotifyKind.DeviceUp or NotifyKind.DeviceDegraded) || !linkSites.Contains(SiteKey(e)))
            .OrderByDescending(e => e.IsBad).ThenBy(e => e.At).ToList();
    }

    internal static string BuildSubject(IReadOnlyList<NotifyEvent> events)
    {
        if (events.Count == 1) return events[0].Icon + " " + events[0].Title;
        var bad = events.Count(e => e.IsBad);
        return bad > 0 ? $"🔴 {bad} problema(s) e {events.Count - bad} normalização(ões)" : $"✅ {events.Count} normalizações";
    }
}

/// <summary>Regras da criptografia do SMTP (testáveis).</summary>
public static class SmtpRules
{
    /// <summary>Modo efetivo. Sem modo gravado (dados/appsettings antigos): UseStartTls=true → STARTTLS;
    /// false → 465 = TLS direto, outras portas = STARTTLS. Nunca "automático".</summary>
    public static SmtpSecurity Effective(SmtpSecurity? security, bool useStartTls, int port) =>
        security is { } s && Enum.IsDefined(s) ? s
        : useStartTls ? SmtpSecurity.StartTls
        : port == 465 ? SmtpSecurity.SslOnConnect : SmtpSecurity.StartTls;

    /// <summary>Modo sugerido pela porta (tela e API quando o modo não é informado).</summary>
    public static SmtpSecurity ForPort(int port) => port == 465 ? SmtpSecurity.SslOnConnect : SmtpSecurity.StartTls;

    public static SecureSocketOptions ToMailKit(SmtpSecurity s) => s switch
    {
        SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        SmtpSecurity.None => SecureSocketOptions.None,
        _ => SecureSocketOptions.StartTls,
    };
}

public sealed class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? User { get; set; }
    public string? Password { get; set; }
    public string? From { get; set; }
    /// <summary>Antigo: true = STARTTLS; false = escolhe pela porta (465 → TLS direto, outras → STARTTLS). Use <see cref="Security"/>.</summary>
    public bool UseStartTls { get; set; } = true;
    /// <summary>StartTls | SslOnConnect | None. Vazio = deduz de UseStartTls e da porta (nunca cai para texto puro sozinho).</summary>
    public SmtpSecurity? Security { get; set; }

    public SmtpSecurity EffectiveSecurity => SmtpRules.Effective(Security, UseStartTls, Port);

    /// <summary>Configurado na tela por um admin da empresa (passa pela proteção contra SSRF); false = appsettings do servidor.</summary>
    internal bool FromTenant { get; init; }
}

public sealed class EmailSender(IConfiguration config, IServiceScopeFactory scopes, SecretBox secrets,
    IOptions<SecurityOptions> security) : INotificationSender
{
    public ChannelType Type => ChannelType.Email;

    /// <summary>SMTP configurado na tela (Configurações → E-mail); se vazio, o do appsettings.</summary>
    public async Task<SmtpOptions> ResolveAsync(Guid tenantId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(x => x.Id == tenantId, ct);
        if (t is not null && !string.IsNullOrWhiteSpace(t.SmtpHost))
            return new SmtpOptions
            {
                Host = t.SmtpHost, Port = t.SmtpPort, User = t.SmtpUser, From = t.SmtpFrom, UseStartTls = t.SmtpUseStartTls,
                Security = t.SmtpSecurity,
                Password = secrets.Unprotect(t.SmtpPasswordProtected), FromTenant = true,
            };
        return config.GetSection("Smtp").Get<SmtpOptions>() ?? new SmtpOptions();
    }

    public async Task SendAsync(NotificationChannel channel, OutgoingMessage message, CancellationToken ct)
    {
        var opt = await ResolveAsync(channel.TenantId, ct);
        await SendWithAsync(opt, channel.Target, message, ct);
    }

    public async Task SendWithAsync(SmtpOptions opt, string recipients, OutgoingMessage message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(opt.Host))
            throw new InvalidOperationException("Servidor de e-mail não configurado (Configurações → E-mail).");

        var html = string.Join("", message.Events.Select(e =>
            $"<tr><td style='padding:6px 10px;font-size:18px'>{e.Icon}</td>" +
            $"<td style='padding:6px 10px'><b>{Esc(e.Title)}</b><br><span style='color:#555'>{Esc(e.Detail)}</span><br>" +
            $"<small style='color:#888'>{e.At.ToOffset(TimeSpan.FromHours(-3)):dd/MM HH:mm}</small></td></tr>"));
        await SendHtmlAsync(opt, recipients, "[Ativos TI] " + message.Subject,
            $"<div style='font-family:Segoe UI,Arial,sans-serif'><table>{html}</table></div>",
            string.Join("\n\n", message.Events.Select(e => $"{e.Title}\n{e.Detail}")), ct);
    }

    /// <summary>Conecta no SMTP (com a proteção contra SSRF para servidor da tela) e envia um e-mail HTML + texto.</summary>
    public async Task SendHtmlAsync(SmtpOptions opt, string recipients, string subject, string html, string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(opt.Host))
            throw new InvalidOperationException("Servidor de e-mail não configurado (Configurações → E-mail).");

        var mail = new MimeMessage();
        mail.From.Add(MailboxAddress.Parse(opt.From ?? opt.User ?? "ativosti@localhost"));
        foreach (var to in recipients.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            mail.To.Add(MailboxAddress.Parse(to));
        mail.Subject = subject;
        mail.Body = new BodyBuilder { HtmlBody = html, TextBody = text }.ToMessageBody();

        using var smtp = new SmtpClient();
        var tls = SmtpRules.ToMailKit(opt.EffectiveSecurity);
        if (opt.FromTenant)
        {
            // Servidor digitado na tela: o MailKit não passa pelo HttpClient protegido, então a checagem de destino
            // (Security:AllowPrivateOutbound) é feita aqui e a conexão vai para o IP já verificado.
            var addresses = await OutboundGuard.ResolveAllowedAsync(opt.Host, security.Value.AllowPrivateOutbound, ct)
                ?? throw new InvalidOperationException(
                    $"Servidor de e-mail '{opt.Host}' não permitido pela política de segurança do servidor (Security:AllowPrivateOutbound).");
            if (addresses.Length == 0) throw new InvalidOperationException($"Servidor de e-mail '{opt.Host}' não encontrado.");
            var socket = await OutboundGuard.ConnectSocketAsync(addresses, opt.Port, ct);
            try { await smtp.ConnectAsync(socket, opt.Host, opt.Port, tls, ct); }
            catch { socket.Dispose(); throw; }
        }
        else await smtp.ConnectAsync(opt.Host, opt.Port, tls, ct);
        if (!string.IsNullOrWhiteSpace(opt.User)) await smtp.AuthenticateAsync(opt.User, opt.Password ?? "", ct);
        await smtp.SendAsync(mail, ct);
        await smtp.DisconnectAsync(true, ct);
    }

    private static string Esc(string s) => System.Net.WebUtility.HtmlEncode(s);
}

/// <summary>Teams via Workflows ("Postar em um canal quando uma solicitação de webhook for recebida").</summary>
public sealed class TeamsSender(IHttpClientFactory http, IOptions<SecurityOptions> security) : INotificationSender
{
    public ChannelType Type => ChannelType.Teams;

    /// <summary>
    /// O TextBlock do Adaptive Card interpreta markdown: nomes de equipamentos/filiais e textos vindos do agente
    /// não podem virar links ([texto](url)), negrito, listas etc. Escapa os caracteres especiais com barra invertida.
    /// </summary>
    internal static string Md(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new System.Text.StringBuilder(s.Length + 8);
        foreach (var c in s)
        {
            // Só o que forma link/ênfase/código em qualquer posição (pontos e hífens de IPs/nomes ficam como estão).
            if (c is '\\' or '*' or '_' or '[' or ']' or '`' or '~')
                sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    public async Task SendAsync(NotificationChannel channel, OutgoingMessage message, CancellationToken ct)
    {
        if (OutboundGuard.ValidateTeamsUrl(channel.Target, security.Value.TeamsAllowedHosts) is { } err)
            throw new InvalidOperationException(err);
        var uri = new Uri(channel.Target.Trim());

        var body = new List<object>
        {
            new { type = "TextBlock", text = Md(message.Subject), weight = "Bolder", size = "Large", wrap = true },
        };
        foreach (var e in message.Events)
        {
            body.Add(new
            {
                type = "Container", separator = true, spacing = "Medium",
                items = new object[]
                {
                    new { type = "TextBlock", text = e.Icon + " " + Md(e.Title), weight = "Bolder",
                          color = e.IsRecovery ? "Good" : e.Level == AlertLevel.Warning ? "Warning" : "Attention", wrap = true },
                    new { type = "TextBlock", text = Md(e.Detail), wrap = true, spacing = "None" },
                    new { type = "TextBlock", text = e.At.ToOffset(TimeSpan.FromHours(-3)).ToString("dd/MM HH:mm"),
                          isSubtle = true, size = "Small", spacing = "None" },
                },
            });
        }

        var payload = new
        {
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    content = new Dictionary<string, object>
                    {
                        ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
                        ["type"] = "AdaptiveCard",
                        ["version"] = "1.4",
                        ["body"] = body,
                    },
                },
            },
        };
        using var client = http.CreateClient("teams");
        using var res = await client.PostAsJsonAsync(uri, payload, ct);
        if (!res.IsSuccessStatusCode)
        {
            // Só um trecho da resposta (não transforma o envio num leitor de páginas arbitrárias).
            var text = await res.Content.ReadAsStringAsync(ct);
            if (text.Length > 200) text = text[..200] + "…";
            throw new InvalidOperationException($"Teams respondeu {(int)res.StatusCode}: {text}");
        }
    }
}

/// <summary>Telegram: um bot (token do BotFather) manda mensagem para um grupo ou pessoa (chat id).</summary>
public sealed class TelegramSender(IHttpClientFactory http, SecretBox secrets) : INotificationSender
{
    public ChannelType Type => ChannelType.Telegram;

    public async Task SendAsync(NotificationChannel channel, OutgoingMessage message, CancellationToken ct)
    {
        var token = secrets.Unprotect(channel.SecretProtected);
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Informe o token do bot do Telegram.");
        static string H(string s) => System.Net.WebUtility.HtmlEncode(s);
        var sb = new System.Text.StringBuilder();
        sb.Append("<b>").Append(H(message.Subject)).Append("</b>\n");
        foreach (var e in message.Events)
            sb.Append('\n').Append(e.Icon).Append(" <b>").Append(H(e.Title)).Append("</b>\n").Append(H(e.Detail))
              .Append("\n<i>").Append(e.At.ToOffset(TimeSpan.FromHours(-3)).ToString("dd/MM HH:mm")).Append("</i>\n");
        var text = sb.ToString();
        if (text.Length > 4000) text = text[..3990] + "…";
        using var client = http.CreateClient("telegram");
        using var res = await client.PostAsJsonAsync($"https://api.telegram.org/bot{token}/sendMessage",
            new { chat_id = channel.Target, text, parse_mode = "HTML", disable_web_page_preview = true }, ct);
        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(ct);
            // Nunca devolve o token: só a descrição do erro do Telegram.
            var desc = System.Text.Json.Nodes.JsonNode.Parse(body)?["description"]?.ToString() ?? $"HTTP {(int)res.StatusCode}";
            throw new InvalidOperationException("Telegram recusou: " + (desc.Length > 200 ? desc[..200] : desc));
        }
    }
}

/// <summary>Guarda segredos (senha do SMTP, token do Telegram) criptografados no banco.</summary>
public sealed class SecretBox(Microsoft.AspNetCore.DataProtection.IDataProtectionProvider provider)
{
    private readonly Microsoft.AspNetCore.DataProtection.IDataProtector _p = provider.CreateProtector("AtivosTI.Secrets.v1");
    public string? Protect(string? plain) => string.IsNullOrEmpty(plain) ? null : _p.Protect(plain);
    public string? Unprotect(string? cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return null;
        try { return _p.Unprotect(cipher); } catch (System.Security.Cryptography.CryptographicException) { return null; }
    }
}

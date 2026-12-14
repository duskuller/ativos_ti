using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>Erro que o técnico entende (vira 409 com a mensagem).</summary>
public sealed class RemoteException(string message) : Exception(message);

public sealed record EnrollRequest(string Hostname, string? Domain, string[]? Ips);
/// <summary>Resposta ao instalador do PC. MeshIdHex = MeshID do .msh (para saber se já está instalado no grupo certo).</summary>
public sealed record EnrollResult(bool Install, string? Reason, string? AgentUrl = null, string? MeshIdHex = null);
/// <summary>Estado do acesso remoto de um equipamento (coluna "Acesso remoto").</summary>
public sealed record RemoteSummary(bool Online, string? LoggedUser, DateTimeOffset? LastSeenAt, string? InUseBy);

/// <summary>Acesso remoto via MeshCentral: inscrição dos PCs, Conectar, sincronização de estado e regras.</summary>
public sealed class RemoteService(IMeshClient mesh, RemoteOptions options)
{
    public const string NotRegistered = "Computador não cadastrado no Ativos TI";
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(2);
    private static readonly RemoteSessionResult[] Open = [RemoteSessionResult.Requested, RemoteSessionResult.Active];

    public static string ShortId(string fullId) { var i = fullId.LastIndexOf('/'); return i >= 0 ? fullId[(i + 1)..] : fullId; }

    public static string MeshIdHex(string meshId) =>
        Convert.ToHexString(Convert.FromBase64String(ShortId(meshId).Replace('@', '+').Replace('$', '/')));

    public static async Task<RemoteSettings> SettingsAsync(AppDb db, Guid tenantId, CancellationToken ct)
    {
        var s = await db.RemoteSettings.FirstOrDefaultAsync(x => x.TenantId == tenantId, ct);
        if (s is not null) return s;
        s = new RemoteSettings { TenantId = tenantId };
        db.RemoteSettings.Add(s);
        await db.SaveChangesAsync(ct);
        return s;
    }

    private async Task<string> EnsureGroupAsync(AppDb db, Guid tenantId, bool force, CancellationToken ct)
    {
        var tenant = await db.Tenants.SingleAsync(t => t.Id == tenantId, ct);
        if (tenant.MeshGroupId is { } existing && !force) return existing;
        var settings = await SettingsAsync(db, tenantId, ct);
        var id = await mesh.EnsureGroupAsync(tenant.MeshGroupId, "Ativos TI - " + tenant.Name, MeshRights.ConsentFlags(settings.PromptUser), ct);
        if (tenant.MeshGroupId != id) { tenant.MeshGroupId = id; await db.SaveChangesAsync(ct); }
        return id;
    }

    private static async Task<List<InventoryService.DeviceRef>> DevicesAsync(AppDb db, Guid tenantId, CancellationToken ct) =>
        await db.Devices.AsNoTracking().Where(d => d.TenantId == tenantId)
            .Select(d => new InventoryService.DeviceRef(d.Id, d.Ip, d.Name)).ToListAsync(ct);

    public async Task<EnrollResult> EnrollAsync(AppDb db, Guid tenantId, EnrollRequest req, CancellationToken ct)
    {
        var host = InventoryRules.NormalizeHost(req.Hostname);
        var ips = (req.Ips ?? []).Select(i => i.Trim()).Where(i => i.Length > 0).ToArray();
        if (InventoryService.Match(await DevicesAsync(db, tenantId, ct), host, req.Domain, ips) is null)
            return new EnrollResult(false, NotRegistered);
        var meshId = await EnsureGroupAsync(db, tenantId, force: false, ct);
        var url = options.PublicUrl!.TrimEnd('/') + "/meshagents?id=4&meshid=" + Uri.EscapeDataString(ShortId(meshId)) + "&installflags=0";
        return new EnrollResult(true, null, url, MeshIdHex(meshId));
    }

    /// <summary>Gera a URL (login de uso único, 60 s) que abre a tela do computador e registra no histórico.</summary>
    public async Task<string> StartSessionAsync(AppDb db, Guid tenantId, User admin, Guid deviceId, DateTimeOffset now, CancellationToken ct)
    {
        var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(d => d.Id == deviceId && d.TenantId == tenantId, ct)
            ?? throw new RemoteException("Equipamento não encontrado.");
        var node = await db.RemoteNodes.Where(n => n.TenantId == tenantId && n.DeviceId == deviceId)
            .OrderByDescending(n => n.Online).ThenByDescending(n => n.LastSeenAt).FirstOrDefaultAsync(ct)
            ?? throw new RemoteException("Agente remoto não instalado neste equipamento.");
        if (!node.Online) throw new RemoteException("Computador desligado ou sem rede no momento.");

        var meshId = await EnsureGroupAsync(db, tenantId, force: false, ct);
        var settings = await SettingsAsync(db, tenantId, ct);
        var meshUser = await mesh.EnsureUserAsync(admin.Id, string.IsNullOrWhiteSpace(admin.Name) ? admin.Email : admin.Name, ct);
        await mesh.GrantAsync(meshId, meshUser, MeshRights.ForTechnician(settings.AllowFiles), ct);

        var cookie = MeshCookie.Encode(new Dictionary<string, object?>
        {
            ["u"] = meshUser, ["a"] = 3, ["once"] = Guid.NewGuid().ToString("N"),
            ["expire"] = now.AddSeconds(60).ToUnixTimeMilliseconds(),
        }, options.Key, now);

        db.RemoteSessions.Add(new RemoteSession
        {
            TenantId = tenantId, DeviceId = deviceId, DeviceName = device.Name, MeshNodeId = node.MeshNodeId,
            UserId = admin.Id, UserName = string.IsNullOrWhiteSpace(admin.Name) ? admin.Email : admin.Name,
            PcUser = node.LoggedUser, StartedAt = now,
        });
        await db.SaveChangesAsync(ct);
        return options.PublicUrl!.TrimEnd('/') + "/?login=" + Uri.EscapeDataString(cookie)
            + "&gotonode=" + Uri.EscapeDataString(ShortId(node.MeshNodeId)) + "&viewmode=11&hide=15";
    }

    /// <summary>Lê os computadores do grupo da empresa e atualiza nós, vínculos e o histórico.</summary>
    public async Task SyncAsync(AppDb db, Guid tenantId, DateTimeOffset now, CancellationToken ct)
    {
        var meshId = (await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == tenantId, ct)).MeshGroupId;
        if (meshId is null) return;
        var nodes = await mesh.ListNodesAsync(meshId, ct); // falha aqui = nada muda (mantém o último estado)
        var devices = await DevicesAsync(db, tenantId, ct);
        var rows = await db.RemoteNodes.Where(n => n.TenantId == tenantId).ToListAsync(ct);
        var seen = new HashSet<string>();
        foreach (var n in nodes)
        {
            seen.Add(n.Id);
            var row = rows.FirstOrDefault(r => r.MeshNodeId == n.Id);
            if (row is null) { row = new RemoteNode { TenantId = tenantId, MeshNodeId = n.Id }; db.RemoteNodes.Add(row); }
            row.Hostname = InventoryRules.NormalizeHost(string.IsNullOrWhiteSpace(n.Name) ? n.Host ?? "" : n.Name);
            if (row.Hostname.Length > 64) row.Hostname = row.Hostname[..64];
            row.Ips = n.Ips;
            row.Online = n.Online;
            row.LoggedUser = n.LoggedUser is { Length: > 120 } lu ? lu[..120] : n.LoggedUser;
            row.DesktopSessions = n.DesktopUsers.Length;
            if (n.Online) row.LastSeenAt = now;
            if (n.Online && !string.IsNullOrWhiteSpace(row.LoggedUser)) { row.LastLoggedUser = row.LoggedUser; row.LastLoggedAt = now; }
            row.UpdatedAt = now;
            row.DeviceId = InventoryService.Match(devices, row.Hostname, null, n.Ips)
                ?? (row.DeviceId is { } keep && devices.Any(d => d.Id == keep) ? keep : null);
        }
        db.RemoteNodes.RemoveRange(rows.Where(r => !seen.Contains(r.MeshNodeId)));

        var open = await db.RemoteSessions.Where(s => s.TenantId == tenantId && Open.Contains(s.Result)).ToListAsync(ct);
        foreach (var s in open)
        {
            var node = nodes.FirstOrDefault(n => n.Id == s.MeshNodeId);
            var inUse = node is not null && node.DesktopUsers.Contains(MeshControlClient.MeshUserId(s.UserId));
            if (inUse) { s.Result = RemoteSessionResult.Active; continue; }
            if (s.Result == RemoteSessionResult.Active) { s.Result = RemoteSessionResult.Ended; s.EndedAt = now; }
            else if (now - s.StartedAt > RequestTimeout) { s.Result = RemoteSessionResult.Refused; s.EndedAt = now; }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Salva as regras e aplica no MeshCentral (consentimento do grupo e direitos dos técnicos).</summary>
    public async Task ApplySettingsAsync(AppDb db, Guid tenantId, bool promptUser, bool allowFiles, CancellationToken ct)
    {
        var s = await SettingsAsync(db, tenantId, ct);
        s.PromptUser = promptUser; s.AllowFiles = allowFiles;
        await db.SaveChangesAsync(ct);
        if ((await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == tenantId, ct)).MeshGroupId is null) return;
        var meshId = await EnsureGroupAsync(db, tenantId, force: true, ct);
        var techs = await db.RemoteSessions.Where(x => x.TenantId == tenantId).Select(x => x.UserId).Distinct().ToListAsync(ct);
        foreach (var u in techs)
            await mesh.GrantAsync(meshId, MeshControlClient.MeshUserId(u), MeshRights.ForTechnician(allowFiles), ct);
    }

    /// <summary>Estado por equipamento para a lista (só lê o banco; nunca chama o MeshCentral).</summary>
    public static async Task<Dictionary<Guid, RemoteSummary>> SummariesAsync(AppDb db, Guid tenantId, CancellationToken ct)
    {
        var nodes = await db.RemoteNodes.AsNoTracking().Where(n => n.TenantId == tenantId && n.DeviceId != null).ToListAsync(ct);
        var active = await db.RemoteSessions.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.Result == RemoteSessionResult.Active && s.DeviceId != null)
            .Select(s => new { s.DeviceId, s.UserName, s.StartedAt }).ToListAsync(ct);
        return nodes.GroupBy(n => n.DeviceId!.Value).ToDictionary(g => g.Key, g =>
        {
            var n = g.OrderByDescending(x => x.Online).ThenByDescending(x => x.LastSeenAt).First();
            var who = active.Where(a => a.DeviceId == g.Key).OrderByDescending(a => a.StartedAt).FirstOrDefault()?.UserName;
            return new RemoteSummary(n.Online, n.LoggedUser, n.LastSeenAt, who);
        });
    }
}

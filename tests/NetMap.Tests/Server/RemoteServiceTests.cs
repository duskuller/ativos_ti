using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

public sealed class FakeMeshClient : IMeshClient
{
    public bool Down { get; set; }
    public Dictionary<string, List<MeshNode>> Nodes { get; } = [];
    public List<string> Groups { get; } = [];
    public List<(string Mesh, string User, long Rights)> Grants { get; } = [];
    public List<(Guid Id, string Name)> Users { get; } = [];
    public int LastConsent { get; private set; }
    private void Fail() { if (Down) throw new MeshUnavailableException("fora do ar"); }

    public Task<string> EnsureGroupAsync(string? existingMeshId, string name, int consentFlags, CancellationToken ct)
    {
        Fail(); LastConsent = consentFlags;
        if (existingMeshId is not null && Groups.Contains(existingMeshId)) return Task.FromResult(existingMeshId);
        var id = "mesh//" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).Replace('+', '@').Replace('/', '$');
        Groups.Add(id); Nodes[id] = [];
        return Task.FromResult(id);
    }
    public Task<string> EnsureUserAsync(Guid userId, string realName, CancellationToken ct)
    { Fail(); Users.Add((userId, realName)); return Task.FromResult(MeshControlClient.MeshUserId(userId)); }
    public Task GrantAsync(string meshId, string meshUserId, long rights, CancellationToken ct)
    { Fail(); Grants.Add((meshId, meshUserId, rights)); return Task.CompletedTask; }
    public Task<IReadOnlyList<MeshNode>> ListNodesAsync(string meshId, CancellationToken ct)
    { Fail(); return Task.FromResult<IReadOnlyList<MeshNode>>(Nodes.TryGetValue(meshId, out var l) ? l : []); }
}

/// <summary>RemoteService: inscrição dos PCs, Conectar, sincronização e isolamento entre empresas.</summary>
public partial class RemoteTests
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(80);
    private static RemoteOptions Opt() => new() { Enabled = true, PublicUrl = "https://srv:4430", LoginKeyHex = Convert.ToHexString(Key) };

    private async Task<(Guid tenant, Guid device, User admin)> SeedAsync(string nome, string ip)
    {
        using var s = Scope(null);
        var db = s.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = nome };
        var site = new Site { TenantId = t.Id, Name = "Matriz" };
        var d = new Device { TenantId = t.Id, SiteId = site.Id, Name = "PC-FIN-01", Ip = ip, Category = DeviceCategory.Desktop };
        var u = new User { TenantId = t.Id, Email = nome + "@x.local", Name = "João", Role = UserRole.Admin };
        db.AddRange(t, site, d, u);
        await db.SaveChangesAsync();
        return (t.Id, d.Id, u);
    }

    [Fact]
    public async Task Enroll_NaoCadastrado_NaoInstala_e_Cadastrado_DevolveAgenteDoGrupoDaEmpresa()
    {
        if (fx.ConnectionString is null) return;
        var (t, _, _) = await SeedAsync("EnrollA", "10.20.0.20");
        var mesh = new FakeMeshClient();
        var svc = new RemoteService(mesh, Opt());
        using var s = Scope(t);
        var db = s.ServiceProvider.GetRequiredService<AppDb>();

        var no = await svc.EnrollAsync(db, t, new EnrollRequest("PC-ESTRANHO", null, ["10.20.0.99"]), default);
        Assert.False(no.Install);
        Assert.Equal("Computador não cadastrado no Ativos TI", no.Reason);
        Assert.Empty(mesh.Groups); // nem cria grupo para PC não cadastrado

        var ok = await svc.EnrollAsync(db, t, new EnrollRequest("qualquer", null, ["10.20.0.20"]), default);
        Assert.True(ok.Install);
        var group = Assert.Single(mesh.Groups);
        Assert.Equal("https://srv:4430/meshagents?id=4&meshid=" + Uri.EscapeDataString(group[6..]) + "&installflags=0", ok.AgentUrl);
        Assert.Equal(96, ok.MeshIdHex!.Length);
        Assert.Equal(group, (await db.Tenants.SingleAsync(x => x.Id == t)).MeshGroupId);
        Assert.Equal(MeshRights.ConsentFlags(true), mesh.LastConsent); // regra padrão: pedir permissão + faixa

        await svc.EnrollAsync(db, t, new EnrollRequest("PC-FIN-01", null, []), default); // pelo nome
        Assert.Single(mesh.Groups); // não recria
    }

    [Fact]
    public async Task Sync_GuardaUltimoUsuarioMesmoDepoisDeSair()
    {
        if (fx.ConnectionString is null) return;
        var (t, _, _) = await SeedAsync("LogonA", "10.21.0.30");
        var mesh = new FakeMeshClient();
        var svc = new RemoteService(mesh, Opt());
        using var s = Scope(t);
        var db = s.ServiceProvider.GetRequiredService<AppDb>();
        await svc.EnrollAsync(db, t, new EnrollRequest("PC-LOG-01", null, ["10.21.0.30"]), default);
        var g = mesh.Groups[0];
        mesh.Nodes[g].Add(new MeshNode("node//n$9", "PC-LOG-01", null, ["10.21.0.30"], true, "EMPRESA\\jose", []));
        await svc.SyncAsync(db, t, Now, default);
        mesh.Nodes[g][0] = mesh.Nodes[g][0] with { LoggedUser = null };
        await svc.SyncAsync(db, t, Now.AddHours(2), default);

        var n = await db.RemoteNodes.SingleAsync(x => x.MeshNodeId == "node//n$9");
        Assert.Null(n.LoggedUser);
        Assert.Equal("EMPRESA\\jose", n.LastLoggedUser);
        Assert.Equal(Now, n.LastLoggedAt);
    }

    [Fact]
    public async Task StartSession_GeraCookieUnicoPorCliqueERegistraHistorico()
    {
        if (fx.ConnectionString is null) return;
        var (t, dev, admin) = await SeedAsync("SessA", "10.21.0.20");
        var mesh = new FakeMeshClient();
        var svc = new RemoteService(mesh, Opt());
        using var s = Scope(t);
        var db = s.ServiceProvider.GetRequiredService<AppDb>();

        var e1 = await Assert.ThrowsAsync<RemoteException>(() => svc.StartSessionAsync(db, t, admin, dev, Now, default));
        Assert.Equal("Agente remoto não instalado neste equipamento.", e1.Message);

        await svc.EnrollAsync(db, t, new EnrollRequest("PC-FIN-01", null, ["10.21.0.20"]), default);
        var g = mesh.Groups[0];
        mesh.Nodes[g].Add(new MeshNode("node//n$1", "PC-FIN-01", null, ["10.21.0.20"], false, null, []));
        await svc.SyncAsync(db, t, Now, default);
        var e2 = await Assert.ThrowsAsync<RemoteException>(() => svc.StartSessionAsync(db, t, admin, dev, Now, default));
        Assert.Equal("Computador desligado ou sem rede no momento.", e2.Message);

        mesh.Nodes[g][0] = mesh.Nodes[g][0] with { Online = true, LoggedUser = "EMPRESA\\maria" };
        await svc.SyncAsync(db, t, Now, default);
        var url1 = await svc.StartSessionAsync(db, t, admin, dev, Now, default);
        var url2 = await svc.StartSessionAsync(db, t, admin, dev, Now, default);
        Assert.StartsWith("https://srv:4430/?login=", url1);
        Assert.Contains("&gotonode=" + Uri.EscapeDataString("n$1") + "&viewmode=11&hide=15", url1);
        Assert.NotEqual(url1, url2);

        var cookie = Uri.UnescapeDataString(url1.Split("login=")[1].Split('&')[0]);
        var o = MeshCookie.Decode(cookie, Key)!;
        Assert.Equal(MeshControlClient.MeshUserId(admin.Id), (string?)o["u"]);
        Assert.Equal(3, (int)o["a"]!);
        Assert.False(string.IsNullOrEmpty((string?)o["once"]));
        Assert.Equal(Now.AddSeconds(60).ToUnixTimeMilliseconds(), (long)o["expire"]!);

        Assert.Contains(mesh.Users, u => u.Id == admin.Id && u.Name == "João");
        Assert.Contains(mesh.Grants, x => x.Mesh == g && x.Rights == MeshRights.ForTechnician(false));
        var hist = await db.RemoteSessions.OrderBy(x => x.StartedAt).ToListAsync();
        Assert.Equal(2, hist.Count);
        Assert.All(hist, h => { Assert.Equal("João", h.UserName); Assert.Equal("EMPRESA\\maria", h.PcUser); Assert.Equal(RemoteSessionResult.Requested, h.Result); });
    }

    [Fact]
    public async Task StartSession_MeshFora_LancaMeshUnavailable()
    {
        if (fx.ConnectionString is null) return;
        var (t, dev, admin) = await SeedAsync("SessDown", "10.22.0.20");
        var mesh = new FakeMeshClient();
        var svc = new RemoteService(mesh, Opt());
        using var s = Scope(t);
        var db = s.ServiceProvider.GetRequiredService<AppDb>();
        await svc.EnrollAsync(db, t, new EnrollRequest("PC-FIN-01", null, []), default);
        mesh.Nodes[mesh.Groups[0]].Add(new MeshNode("node//d1", "PC-FIN-01", null, [], true, null, []));
        await svc.SyncAsync(db, t, Now, default);
        mesh.Down = true;
        await Assert.ThrowsAsync<MeshUnavailableException>(() => svc.StartSessionAsync(db, t, admin, dev, Now, default));
        await Assert.ThrowsAsync<MeshUnavailableException>(() => svc.SyncAsync(db, t, Now, default));
        Assert.True((await db.RemoteNodes.SingleAsync()).Online); // falha não apaga o último estado conhecido
    }

    [Fact]
    public async Task Sync_DoisTenantsMesmoHostname_NaoMistura_e_AtualizaHistorico()
    {
        if (fx.ConnectionString is null) return;
        var (ta, devA, admin) = await SeedAsync("SyncA", "10.23.0.20");
        var (tb, devB, _) = await SeedAsync("SyncB", "10.23.0.20");
        var mesh = new FakeMeshClient();
        var svc = new RemoteService(mesh, Opt());

        using (var s = Scope(ta)) await svc.EnrollAsync(s.ServiceProvider.GetRequiredService<AppDb>(), ta, new EnrollRequest("PC-FIN-01", null, []), default);
        using (var s = Scope(tb)) await svc.EnrollAsync(s.ServiceProvider.GetRequiredService<AppDb>(), tb, new EnrollRequest("PC-FIN-01", null, []), default);
        Assert.Equal(2, mesh.Groups.Count);
        mesh.Nodes[mesh.Groups[0]].Add(new MeshNode("node//a", "PC-FIN-01", null, ["10.23.0.20"], true, null, []));
        mesh.Nodes[mesh.Groups[1]].Add(new MeshNode("node//b", "PC-FIN-01", null, ["10.23.0.20"], true, null, []));

        using (var s = Scope(ta))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            await svc.SyncAsync(db, ta, Now, default);
            var n = await db.RemoteNodes.SingleAsync();
            Assert.Equal(("node//a", devA), (n.MeshNodeId, n.DeviceId!.Value));

            // Sessão aberta: técnico aparece no nó → Ativa; some → Encerrada.
            await svc.StartSessionAsync(db, ta, admin, devA, Now, default);
            mesh.Nodes[mesh.Groups[0]][0] = mesh.Nodes[mesh.Groups[0]][0] with { DesktopUsers = [MeshControlClient.MeshUserId(admin.Id)] };
            await svc.SyncAsync(db, ta, Now.AddSeconds(30), default);
            Assert.Equal(RemoteSessionResult.Active, (await db.RemoteSessions.SingleAsync()).Result);
            Assert.Equal("João", (await RemoteService.SummariesAsync(db, ta, default))[devA].InUseBy);

            mesh.Nodes[mesh.Groups[0]][0] = mesh.Nodes[mesh.Groups[0]][0] with { DesktopUsers = [] };
            await svc.SyncAsync(db, ta, Now.AddMinutes(10), default);
            var h = await db.RemoteSessions.SingleAsync();
            Assert.Equal(RemoteSessionResult.Ended, h.Result);
            Assert.Equal(Now.AddMinutes(10), h.EndedAt);
        }

        using (var s = Scope(tb))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            await svc.SyncAsync(db, tb, Now, default);
            var n = await db.RemoteNodes.SingleAsync();
            Assert.Equal(("node//b", devB), (n.MeshNodeId, n.DeviceId!.Value));

            // Pedido que nunca virou sessão (recusado/cancelado) fecha após 2 minutos.
            await svc.StartSessionAsync(db, tb, await db.Users.SingleAsync(), devB, Now, default);
            await svc.SyncAsync(db, tb, Now.AddMinutes(1), default);
            Assert.Equal(RemoteSessionResult.Requested, (await db.RemoteSessions.SingleAsync()).Result);
            await svc.SyncAsync(db, tb, Now.AddMinutes(3), default);
            Assert.Equal(RemoteSessionResult.Refused, (await db.RemoteSessions.SingleAsync()).Result);

            // Nó removido do MeshCentral some da lista.
            mesh.Nodes[mesh.Groups[1]].Clear();
            await svc.SyncAsync(db, tb, Now.AddMinutes(4), default);
            Assert.Empty(await db.RemoteNodes.ToListAsync());
        }
    }

    [Fact]
    public async Task ApplySettings_AtualizaConsentimentoEDireitosDosTecnicos()
    {
        if (fx.ConnectionString is null) return;
        var (t, dev, admin) = await SeedAsync("ApplyA", "10.24.0.20");
        var mesh = new FakeMeshClient();
        var svc = new RemoteService(mesh, Opt());
        using var s = Scope(t);
        var db = s.ServiceProvider.GetRequiredService<AppDb>();
        await svc.EnrollAsync(db, t, new EnrollRequest("PC-FIN-01", null, []), default);
        mesh.Nodes[mesh.Groups[0]].Add(new MeshNode("node//x", "PC-FIN-01", null, [], true, null, []));
        await svc.SyncAsync(db, t, Now, default);
        await svc.StartSessionAsync(db, t, admin, dev, Now, default);

        await svc.ApplySettingsAsync(db, t, promptUser: false, allowFiles: true, default);
        var st = await db.RemoteSettings.SingleAsync();
        Assert.Equal((false, true), (st.PromptUser, st.AllowFiles));
        Assert.Equal(MeshRights.ConsentFlags(false), mesh.LastConsent);
        Assert.Equal(MeshRights.ForTechnician(true), mesh.Grants[^1].Rights);
    }
}

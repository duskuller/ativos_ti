using System.Text.Json.Nodes;
using NetMap.Server.Services;

namespace NetMap.Tests.Server;

/// <summary>Cliente do MeshCentral: comandos enviados e leitura das respostas (transporte falso).</summary>
public class MeshControlClientTests
{
    private sealed class FakeTransport(Func<JsonObject, JsonObject?> reply) : IMeshTransport
    {
        public List<JsonObject> Sent { get; } = [];
        public Task<JsonObject> SendAsync(JsonObject command, CancellationToken ct)
        {
            Sent.Add(command);
            var r = reply(command);
            return r is null ? throw new MeshUnavailableException("sem resposta") : Task.FromResult(r);
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static (MeshControlClient client, FakeTransport t) Make(Func<JsonObject, JsonObject?> reply)
    {
        var t = new FakeTransport(reply);
        return (new MeshControlClient(_ => Task.FromResult<IMeshTransport>(t)), t);
    }

    [Fact]
    public async Task EnsureGroup_EnviaCreatemeshComNomeETipo2()
    {
        var (c, t) = Make(cmd => new JsonObject { ["action"] = "createmesh", ["result"] = "ok", ["meshid"] = "mesh//abc$1" });
        var id = await c.EnsureGroupAsync(null, "Ativos TI - Minha Empresa", 73, default);
        Assert.Equal("mesh//abc$1", id);
        var sent = Assert.Single(t.Sent);
        Assert.Equal("createmesh", (string?)sent["action"]);
        Assert.Equal(2, (int)sent["meshtype"]!);
        Assert.Equal(73, (int)sent["consent"]!);
        Assert.Equal("Ativos TI - Minha Empresa", (string?)sent["meshname"]);
    }

    [Fact]
    public async Task EnsureGroup_ExistenteNaoRecria()
    {
        var (c, t) = Make(cmd => (string?)cmd["action"] switch
        {
            "meshes" => new JsonObject { ["meshes"] = new JsonArray(new JsonObject { ["_id"] = "mesh//abc$1", ["name"] = "X" }) },
            "editmesh" => new JsonObject { ["result"] = "ok" },
            _ => null,
        });
        Assert.Equal("mesh//abc$1", await c.EnsureGroupAsync("mesh//abc$1", "X", 65, default));
        Assert.DoesNotContain(t.Sent, s => (string?)s["action"] == "createmesh");
        Assert.Contains(t.Sent, s => (string?)s["action"] == "editmesh" && (int)s["consent"]! == 65);
    }

    [Fact]
    public async Task EnsureGroup_ApagadoNoMeshCentral_CriaDeNovo()
    {
        var (c, t) = Make(cmd => (string?)cmd["action"] switch
        {
            "meshes" => new JsonObject { ["meshes"] = new JsonArray() },
            "createmesh" => new JsonObject { ["result"] = "ok", ["meshid"] = "mesh//novo" },
            _ => null,
        });
        Assert.Equal("mesh//novo", await c.EnsureGroupAsync("mesh//velho", "X", 65, default));
    }

    [Fact]
    public async Task EnsureUser_JaExiste_AtualizaNome()
    {
        var uid = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var (c, t) = Make(cmd => (string?)cmd["action"] switch
        {
            "adduser" => new JsonObject { ["result"] = "User already exists", ["msgid"] = 7 },
            "edituser" => new JsonObject { ["result"] = "ok" },
            _ => null,
        });
        var id = await c.EnsureUserAsync(uid, "João (TI)", default);
        Assert.Equal("user//ati-11111111222233334444555555555555", id);
        var add = t.Sent.First(s => (string?)s["action"] == "adduser");
        Assert.Equal("ati-11111111222233334444555555555555", (string?)add["username"]);
        Assert.True((bool)add["randomPassword"]!);
        Assert.Equal("João (TI)", (string?)t.Sent.First(s => (string?)s["action"] == "edituser")["realname"]);
    }

    [Fact]
    public async Task Grant_aceita_resposta_real_do_addmeshuser()
    {
        // Resposta real do MeshCentral 1.3.2: result é um texto, o sucesso vem em success/failed.
        var (c, t) = Make(cmd => new JsonObject
        {
            ["action"] = "addmeshuser", ["result"] = "Added user ati-123", ["success"] = 1, ["failed"] = 0,
        });
        await c.GrantAsync("mesh//a", "user//ati-123", 8, default);
        Assert.Equal("addmeshuser", (string?)Assert.Single(t.Sent)["action"]);
    }

    [Fact]
    public async Task Grant_usuario_desconhecido_vira_excecao()
    {
        var (c, _) = Make(cmd => new JsonObject
        {
            ["action"] = "addmeshuser", ["result"] = "Unknown user ati-123", ["success"] = 0, ["failed"] = 1,
        });
        var e = await Assert.ThrowsAsync<MeshUnavailableException>(() => c.GrantAsync("mesh//a", "user//ati-123", 8, default));
        Assert.Contains("Unknown user", e.Message);
    }

    [Fact]
    public async Task Erro_do_MeshCentral_vira_excecao()
    {
        var (c, _) = Make(cmd => new JsonObject { ["result"] = "Access denied" });
        var e = await Assert.ThrowsAsync<MeshUnavailableException>(() => c.GrantAsync("mesh//a", "user//b", 8, default));
        Assert.Contains("Access denied", e.Message);
    }

    [Fact]
    public async Task ListNodes_MapeiaOnlineUsuarioESessoes()
    {
        var (c, t) = Make(cmd => new JsonObject
        {
            ["nodes"] = new JsonObject
            {
                ["mesh//abc"] = new JsonArray(
                    new JsonObject { ["_id"] = "node//n1", ["name"] = "PC-FIN-01", ["host"] = "pc-fin-01.empresa.local", ["ip"] = "10.7.1.20",
                        ["conn"] = 1, ["users"] = new JsonArray("EMPRESA\\maria.souza"),
                        ["sessions"] = new JsonObject { ["kvm"] = new JsonObject { ["user//ati-aa"] = 1 } } },
                    new JsonObject { ["_id"] = "node//n2", ["name"] = "NB-GERENTE", ["conn"] = 0 }),
            },
        });
        var nodes = await c.ListNodesAsync("mesh//abc", default);
        Assert.Equal("nodes", (string?)t.Sent[0]["action"]);
        Assert.Equal("mesh//abc", (string?)t.Sent[0]["meshid"]);
        var n1 = nodes.Single(n => n.Id == "node//n1");
        Assert.True(n1.Online);
        Assert.Equal("EMPRESA\\maria.souza", n1.LoggedUser);
        Assert.Equal(["10.7.1.20"], n1.Ips);
        Assert.Equal(["user//ati-aa"], n1.DesktopUsers);
        var n2 = nodes.Single(n => n.Id == "node//n2");
        Assert.False(n2.Online);
        Assert.Empty(n2.DesktopUsers);
    }

    [Fact]
    public async Task SemResposta_LancaMeshUnavailable()
    {
        var (c, _) = Make(_ => null);
        await Assert.ThrowsAsync<MeshUnavailableException>(() => c.ListNodesAsync("mesh//a", default));
    }
}

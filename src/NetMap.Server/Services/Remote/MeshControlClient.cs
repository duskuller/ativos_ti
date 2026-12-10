using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace NetMap.Server.Services;

/// <summary>MeshCentral fora do ar, sem resposta ou recusando o comando.</summary>
public sealed class MeshUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Computador como o MeshCentral o vê.</summary>
public sealed record MeshNode(string Id, string Name, string? Host, string[] Ips, bool Online, string? LoggedUser, string[] DesktopUsers);

public interface IMeshClient
{
    /// <summary>Garante o grupo da empresa (cria se não existir) com o consentimento pedido; devolve o id completo ("mesh//...").</summary>
    Task<string> EnsureGroupAsync(string? existingMeshId, string name, int consentFlags, CancellationToken ct);
    /// <summary>Garante o usuário espelho do administrador (nome real aparece no aviso e na faixa); devolve "user//ati-...".</summary>
    Task<string> EnsureUserAsync(Guid userId, string realName, CancellationToken ct);
    Task GrantAsync(string meshId, string meshUserId, long rights, CancellationToken ct);
    Task<IReadOnlyList<MeshNode>> ListNodesAsync(string meshId, CancellationToken ct);
}

/// <summary>Uma conversa (pedido → resposta com o mesmo responseid) com o /control.ashx.</summary>
public interface IMeshTransport : IAsyncDisposable
{
    Task<JsonObject> SendAsync(JsonObject command, CancellationToken ct);
}

/// <summary>Fala com o MeshCentral pelo WebSocket de controle. Uma conexão por operação (sem conexão eterna).</summary>
public sealed class MeshControlClient(Func<CancellationToken, Task<IMeshTransport>> connect) : IMeshClient
{
    public static string MeshUserName(Guid userId) => "ati-" + userId.ToString("N");
    public static string MeshUserId(Guid userId) => "user//" + MeshUserName(userId);

    public async Task<string> EnsureGroupAsync(string? existingMeshId, string name, int consentFlags, CancellationToken ct)
    {
        await using var t = await connect(ct);
        if (!string.IsNullOrEmpty(existingMeshId))
        {
            var meshes = await t.SendAsync(new JsonObject { ["action"] = "meshes" }, ct);
            var exists = (meshes["meshes"] as JsonArray)?.Any(m => (string?)m?["_id"] == existingMeshId) == true;
            if (exists)
            {
                Check(await t.SendAsync(new JsonObject { ["action"] = "editmesh", ["meshid"] = existingMeshId, ["consent"] = consentFlags }, ct), "editmesh");
                return existingMeshId;
            }
        }
        var r = Check(await t.SendAsync(new JsonObject
        {
            ["action"] = "createmesh", ["meshname"] = name, ["meshtype"] = 2, ["consent"] = consentFlags,
            ["desc"] = "Criado pelo Ativos TI. Não altere por aqui.",
        }, ct), "createmesh");
        return (string?)r["meshid"] ?? throw new MeshUnavailableException("MeshCentral não devolveu o id do grupo.");
    }

    public async Task<string> EnsureUserAsync(Guid userId, string realName, CancellationToken ct)
    {
        await using var t = await connect(ct);
        var add = await t.SendAsync(new JsonObject
        {
            ["action"] = "adduser", ["username"] = MeshUserName(userId), ["randomPassword"] = true, ["realname"] = realName,
        }, ct);
        var result = (string?)add["result"];
        if (result != "ok")
        {
            if ((int?)add["msgid"] != 7 && result != "User already exists") Check(add, "adduser");
            Check(await t.SendAsync(new JsonObject { ["action"] = "edituser", ["id"] = MeshUserId(userId), ["realname"] = realName }, ct), "edituser");
        }
        return MeshUserId(userId);
    }

    public async Task GrantAsync(string meshId, string meshUserId, long rights, CancellationToken ct)
    {
        await using var t = await connect(ct);
        var r = await t.SendAsync(new JsonObject
        {
            ["action"] = "addmeshuser", ["meshid"] = meshId, ["userid"] = meshUserId, ["meshadmin"] = rights,
        }, ct);
        // O addmeshuser responde result = "Added user ..." (texto); o sucesso de verdade vem em success/failed.
        // Erros de validação vêm só com result (sem success).
        if ((int?)r["success"] is > 0 && (int?)r["failed"] is null or 0) return;
        throw new MeshUnavailableException("MeshCentral recusou addmeshuser: " + ((string?)r["result"] ?? "sem detalhe"));
    }

    public async Task<IReadOnlyList<MeshNode>> ListNodesAsync(string meshId, CancellationToken ct)
    {
        await using var t = await connect(ct);
        var r = await t.SendAsync(new JsonObject { ["action"] = "nodes", ["meshid"] = meshId }, ct);
        if (r["result"] is JsonValue) Check(r, "nodes");
        var list = new List<MeshNode>();
        if (r["nodes"] is not JsonObject byMesh) return list;
        foreach (var (_, arr) in byMesh)
        {
            if (arr is not JsonArray nodes) continue;
            foreach (var n in nodes.OfType<JsonObject>())
            {
                var id = (string?)n["_id"];
                if (id is null) continue;
                var conn = n["conn"] is JsonValue cv && cv.TryGetValue<int>(out var c) ? c : 0;
                var ip = (string?)n["ip"];
                var users = (n["users"] as JsonArray)?.Select(u => (string?)u).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u));
                var kvm = (n["sessions"] as JsonObject)?["kvm"] as JsonObject;
                list.Add(new MeshNode(id, (string?)n["name"] ?? "", (string?)n["host"],
                    string.IsNullOrWhiteSpace(ip) ? [] : [ip], (conn & 1) != 0, users,
                    kvm?.Select(k => k.Key).ToArray() ?? []));
            }
        }
        return list;
    }

    private static JsonObject Check(JsonObject r, string action)
    {
        var result = (string?)r["result"];
        if (result is not null && result != "ok") throw new MeshUnavailableException($"MeshCentral recusou {action}: {result}");
        return r;
    }
}

/// <summary>Transporte real: wss://.../control.ashx?auth=&lt;cookie&gt;.</summary>
public sealed class MeshWebSocketTransport : IMeshTransport
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private readonly ClientWebSocket _ws = new();
    private int _next;

    private MeshWebSocketTransport() { }

    public static async Task<IMeshTransport> ConnectAsync(RemoteOptions o, DateTimeOffset now, CancellationToken ct)
    {
        var t = new MeshWebSocketTransport();
        if (o.TrustAnyCertificate) t._ws.Options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        var cookie = MeshCookie.Encode(new Dictionary<string, object?> { ["u"] = "user//" + o.ServiceUser.ToLowerInvariant(), ["a"] = 3 }, o.Key, now);
        var url = new Uri(o.InternalUrl.TrimEnd('/') + "/control.ashx?auth=" + Uri.EscapeDataString(cookie));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        try { await t._ws.ConnectAsync(url, cts.Token); }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or HttpRequestException)
        {
            t._ws.Dispose();
            throw new MeshUnavailableException("Não foi possível conectar ao serviço de acesso remoto (MeshCentral).", e);
        }
        return t;
    }

    public async Task<JsonObject> SendAsync(JsonObject command, CancellationToken ct)
    {
        var id = "ati" + Interlocked.Increment(ref _next);
        command["responseid"] = id;
        command["tag"] = id; // alguns comandos (ex.: meshes) só devolvem o tag
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        try
        {
            await _ws.SendAsync(Encoding.UTF8.GetBytes(command.ToJsonString()), WebSocketMessageType.Text, true, cts.Token);
            var buffer = new byte[64 * 1024];
            while (true)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult res;
                do
                {
                    res = await _ws.ReceiveAsync(buffer, cts.Token);
                    if (res.MessageType == WebSocketMessageType.Close) throw new MeshUnavailableException("MeshCentral encerrou a conexão (login recusado?).");
                    ms.Write(buffer, 0, res.Count);
                    if (ms.Length > 32 * 1024 * 1024) throw new MeshUnavailableException("Resposta grande demais do MeshCentral.");
                } while (!res.EndOfMessage);
                if (JsonNode.Parse(ms.ToArray()) is not JsonObject msg) continue;
                if ((string?)msg["action"] == "close") throw new MeshUnavailableException("MeshCentral recusou o login do Ativos TI: " + (string?)msg["cause"]);
                if ((string?)msg["responseid"] == id || ((string?)msg["tag"] == id && (string?)msg["action"] == (string?)command["action"])) return msg;
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new MeshUnavailableException("O serviço de acesso remoto (MeshCentral) não respondeu.", e);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { if (_ws.State == WebSocketState.Open) await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { }
        _ws.Dispose();
    }
}

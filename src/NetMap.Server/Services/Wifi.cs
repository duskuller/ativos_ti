using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>Uma antena como o ExtremeCloud IQ a descreve.</summary>
public sealed record XiqAp(string Id, string Name, string? Ip, string? Serial, string? Mac, bool? Connected, int? Clients, string? Model);

public sealed class XiqException(string message) : Exception(message);

public interface IXiqClient
{
    /// <summary>Lista as antenas da conta com o número de aparelhos conectados em cada uma.</summary>
    Task<IReadOnlyList<XiqAp>> ListApsAsync(string baseUrl, string token, CancellationToken ct);
}

/// <summary>
/// Cliente somente leitura da API do ExtremeCloud IQ (<c>https://api.extremecloudiq.com</c>), com a chave da API
/// ("API Token") no cabeçalho Bearer. Usa <c>GET /devices</c> (paginado) e, se a lista de equipamentos não trouxer o
/// número de aparelhos, conta <c>GET /clients/active</c> por antena. A leitura é tolerante: campos ausentes viram null.
/// </summary>
public sealed class XiqClient(IHttpClientFactory http) : IXiqClient
{
    private const int PageSize = 100;
    private const int MaxDevicePages = 50;
    private const int MaxClientPages = 300;

    public async Task<IReadOnlyList<XiqAp>> ListApsAsync(string baseUrl, string token, CancellationToken ct)
    {
        var root = BaseUri(baseUrl);
        using var client = http.CreateClient("xiq");
        var aps = new List<XiqAp>();
        for (var page = 1; page <= MaxDevicePages; page++)
        {
            var node = await GetAsync(client, new Uri(root, $"devices?page={page}&limit={PageSize}&views=FULL"), token, ct);
            var (items, totalPages) = ParseDevices(node);
            aps.AddRange(items);
            if (page >= totalPages || items.Count == 0 && totalPages <= 1) break;
        }
        if (aps.Count > 0 && aps.All(a => a.Clients is null))
        {
            var counts = new Dictionary<string, int>();
            for (var page = 1; page <= MaxClientPages; page++)
            {
                var node = await GetAsync(client, new Uri(root, $"clients/active?page={page}&limit={PageSize}"), token, ct);
                var totalPages = CountClients(node, counts);
                if (page >= totalPages) break;
            }
            aps = aps.Select(a => a with { Clients = counts.GetValueOrDefault(a.Id) }).ToList();
        }
        return aps;
    }

    internal static Uri BaseUri(string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl?.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            throw new XiqException("Endereço da API inválido: use https://api.extremecloudiq.com.");
        var s = u.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/";
        return new Uri(s);
    }

    private static async Task<JsonNode> GetAsync(HttpClient client, Uri uri, string token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        HttpResponseMessage res;
        try { res = await client.SendAsync(req, ct); }
        catch (HttpRequestException ex) { throw new XiqException($"Não foi possível falar com o ExtremeCloud IQ: {ex.Message}"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new XiqException("O ExtremeCloud IQ demorou demais para responder."); }
        using (res)
        {
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new XiqException("A chave da API foi recusada pelo ExtremeCloud IQ. Gere outra em Global Settings → API Token Management (permissão de leitura de equipamentos e clientes).");
            if (res.StatusCode == HttpStatusCode.TooManyRequests)
                throw new XiqException("O ExtremeCloud IQ pediu para esperar (limite de consultas). Tentaremos de novo na próxima leitura.");
            if (!res.IsSuccessStatusCode)
                throw new XiqException($"O ExtremeCloud IQ respondeu com erro {(int)res.StatusCode}.");
            try { return JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)) ?? throw new XiqException("Resposta vazia do ExtremeCloud IQ."); }
            catch (JsonException) { throw new XiqException("Resposta inesperada do ExtremeCloud IQ (não é JSON)."); }
        }
    }

    /// <summary>Uma página de <c>GET /devices</c>: só as antenas (função "AP" ou sem função informada).</summary>
    internal static (List<XiqAp> Items, int TotalPages) ParseDevices(JsonNode node)
    {
        var list = new List<XiqAp>();
        var data = node is JsonArray arr ? arr : node["data"] as JsonArray;
        foreach (var d in data ?? [])
        {
            if (d is not JsonObject o) continue;
            var function = Str(o, "device_function");
            var product = Str(o, "product_type");
            var isAp = function is null ? product is null || !product.StartsWith("SR", StringComparison.OrdinalIgnoreCase)
                : function.Contains("AP", StringComparison.OrdinalIgnoreCase);
            if (!isAp) continue;
            var id = Str(o, "id");
            if (id is null) continue;
            var name = Str(o, "hostname") ?? Str(o, "host_name") ?? Str(o, "name") ?? id;
            list.Add(new XiqAp(id, Trim(name, 120)!, Trim(Str(o, "ip_address") ?? Str(o, "ip"), 64), Trim(Str(o, "serial_number"), 60),
                Trim(Str(o, "mac_address"), 32), Bool(o, "connected"), Int(o, "active_clients") ?? Int(o, "client_count") ?? Int(o, "clients"),
                Trim(product ?? Str(o, "device_model"), 60)));
        }
        var total = node is JsonObject root ? Int(root, "total_pages") ?? 1 : 1;
        return (list, Math.Max(1, total));
    }

    /// <summary>Uma página de <c>GET /clients/active</c>: soma 1 por cliente na antena (<c>device_id</c>).</summary>
    internal static int CountClients(JsonNode node, Dictionary<string, int> counts)
    {
        var data = node is JsonArray arr ? arr : node["data"] as JsonArray;
        foreach (var c in data ?? [])
        {
            if (c is not JsonObject o) continue;
            var dev = Str(o, "device_id");
            if (dev is null) continue;
            counts[dev] = counts.GetValueOrDefault(dev) + 1;
        }
        return node is JsonObject root ? Math.Max(1, Int(root, "total_pages") ?? 1) : 1;
    }

    private static string? Str(JsonObject o, string key) => o[key] switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim(),
        JsonValue v when v.TryGetValue<long>(out var l) => l.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => null,
    };

    private static int? Int(JsonObject o, string key) => o[key] switch
    {
        JsonValue v when v.TryGetValue<int>(out var i) => i,
        JsonValue v when v.TryGetValue<long>(out var l) => (int)Math.Clamp(l, int.MinValue, int.MaxValue),
        JsonValue v when v.TryGetValue<double>(out var d) && double.IsFinite(d) => (int)d,
        JsonValue v when v.TryGetValue<string>(out var s) && int.TryParse(s, out var p) => p,
        _ => null,
    };

    private static bool? Bool(JsonObject o, string key) => o[key] switch
    {
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) && bool.TryParse(s, out var p) => p,
        _ => null,
    };

    private static string? Trim(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}

/// <summary>Resultado de uma leitura do ExtremeCloud IQ para uma empresa.</summary>
public sealed record WifiSyncResult(bool Ok, string? Error, int Found, int Matched, int Clients, IReadOnlyList<XiqAp> Unmatched);

/// <summary>
/// Lê as antenas do ExtremeCloud IQ, liga cada uma a um equipamento cadastrado (número de série, IP ou nome),
/// grava o número de aparelhos no estado do equipamento e no histórico de 5 minutos e avisa o painel.
/// </summary>
public sealed class WifiSync(AppDb db, IXiqClient xiq, SecretBox secrets, StatusBroadcaster broadcaster, TimeProvider time)
{
    public async Task<WifiSyncResult> SyncAsync(Guid tenantId, CancellationToken ct)
    {
        var settings = await db.WifiSettings.FirstOrDefaultAsync(x => x.TenantId == tenantId, ct);
        if (settings is null) return new(false, "Integração não configurada.", 0, 0, 0, []);
        var token = secrets.Unprotect(settings.TokenProtected);
        var now = time.GetUtcNow();
        settings.LastSyncAt = now;
        if (string.IsNullOrEmpty(token))
        {
            settings.LastError = "Informe a chave da API do ExtremeCloud IQ.";
            await db.SaveChangesAsync(ct);
            return new(false, settings.LastError, 0, 0, 0, []);
        }
        IReadOnlyList<XiqAp> aps;
        try { aps = await xiq.ListApsAsync(settings.ApiUrl, token, ct); }
        catch (XiqException ex)
        {
            settings.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
            await db.SaveChangesAsync(ct);
            return new(false, settings.LastError, 0, 0, 0, []);
        }
        var result = await ApplyAsync(tenantId, aps, now, ct);
        settings.LastError = null;
        settings.LastOkAt = now;
        settings.ApsFound = result.Found;
        settings.ApsMatched = result.Matched;
        settings.UnmatchedJson = JsonSerializer.Serialize(result.Unmatched.Take(200), JsonDefaults.Options);
        await db.SaveChangesAsync(ct);
        return result;
    }

    /// <summary>Grava a leitura (também usado pelo modo demonstração).</summary>
    public async Task<WifiSyncResult> ApplyAsync(Guid tenantId, IReadOnlyList<XiqAp> aps, DateTimeOffset now, CancellationToken ct)
    {
        var devices = await db.Devices.Include(d => d.State).Where(d => d.TenantId == tenantId).ToListAsync(ct);
        var matches = Match(aps, devices);
        var unmatched = aps.Where(a => !matches.ContainsKey(a.Id)).ToList();
        var bucket = WifiRules.BucketOf(now);
        var total = 0;
        foreach (var (apId, device) in matches)
        {
            var ap = aps.First(a => a.Id == apId);
            var clients = Math.Max(0, ap.Clients ?? 0);
            total += clients;
            if (device.State is null)
            {
                device.State = new DeviceState
                {
                    DeviceId = device.Id, TenantId = tenantId, Status = DeviceStatus.Unknown, Since = now, LastUpdate = now,
                };
                db.DeviceStates.Add(device.State);
            }
            device.State.WifiClients = clients;
            device.State.WifiAt = now;
            device.State.WifiConnected = ap.Connected;
        }
        await db.SaveChangesAsync(ct);
        foreach (var (apId, device) in matches)
        {
            var clients = Math.Max(0, aps.First(a => a.Id == apId).Clients ?? 0);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "WifiClientSamples" ("TenantId", "DeviceId", "BucketStart", "Clients", "MaxClients", "Samples")
                VALUES ({tenantId}, {device.Id}, {bucket}, {(double)clients}, {clients}, 1)
                ON CONFLICT ("DeviceId", "BucketStart") DO UPDATE SET
                    "Clients" = ("WifiClientSamples"."Clients" * "WifiClientSamples"."Samples" + EXCLUDED."Clients") / ("WifiClientSamples"."Samples" + 1),
                    "MaxClients" = GREATEST("WifiClientSamples"."MaxClients", EXCLUDED."MaxClients"),
                    "Samples" = "WifiClientSamples"."Samples" + 1
                """, ct);
        }
        if (matches.Count > 0) broadcaster.RequestUpdate(tenantId);
        return new(true, null, aps.Count, matches.Count, total, unmatched);
    }

    /// <summary>
    /// Liga cada antena do ExtremeCloud IQ a um equipamento: primeiro pelo número de série, depois pelo IP e por fim
    /// pelo nome (sem domínio, sem diferença de maiúsculas). Cada equipamento recebe no máximo uma antena;
    /// antenas cadastradas como "Antena / Access Point" têm preferência nos empates de nome/IP.
    /// </summary>
    internal static Dictionary<string, Device> Match(IReadOnlyList<XiqAp> aps, IReadOnlyList<Device> devices)
    {
        var result = new Dictionary<string, Device>();
        var used = new HashSet<Guid>();
        var ordered = devices.Where(d => d.Enabled).OrderBy(d => d.Category == DeviceCategory.AccessPoint ? 0 : 1).ThenBy(d => d.Name).ToList();
        void Pass(Func<XiqAp, Device, bool> same)
        {
            foreach (var ap in aps)
            {
                if (result.ContainsKey(ap.Id)) continue;
                var d = ordered.FirstOrDefault(x => !used.Contains(x.Id) && same(ap, x));
                if (d is null) continue;
                result[ap.Id] = d;
                used.Add(d.Id);
            }
        }
        Pass((a, d) => !string.IsNullOrWhiteSpace(a.Serial) && string.Equals(a.Serial, d.SerialNumber?.Trim(), StringComparison.OrdinalIgnoreCase));
        Pass((a, d) => !string.IsNullOrWhiteSpace(a.Ip) && a.Ip != "0.0.0.0" && string.Equals(a.Ip, d.Ip.Trim(), StringComparison.OrdinalIgnoreCase));
        Pass((a, d) => WifiRules.MatchKey(a.Name) is { Length: > 0 } k && (k == WifiRules.MatchKey(d.Name) || k == WifiRules.MatchKey(d.Ip)));
        return result;
    }
}

/// <summary>Lê o ExtremeCloud IQ a cada 5 minutos para cada empresa com a integração ligada e limpa o histórico (90 dias).</summary>
public sealed class WifiPoller(IServiceScopeFactory scopes, ILogger<WifiPoller> log, TimeProvider time) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(40), time, ct); } catch (OperationCanceledException) { return; }
        var lastClean = DateTimeOffset.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                List<Guid> tenants;
                using (var scope = scopes.CreateScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                    tenants = await db.WifiSettings.IgnoreQueryFilters()
                        .Where(x => x.Enabled && x.TokenProtected != null).Select(x => x.TenantId).ToListAsync(ct);
                    if (time.GetUtcNow() - lastClean > TimeSpan.FromHours(24))
                    {
                        lastClean = time.GetUtcNow();
                        var limit = lastClean.AddDays(-WifiRules.RetentionDays);
                        var n = await db.WifiClientSamples.IgnoreQueryFilters().Where(x => x.BucketStart < limit).ExecuteDeleteAsync(ct);
                        if (n > 0) log.LogInformation("Histórico de Wi-Fi: {Count} registro(s) antigos apagados", n);
                    }
                }
                foreach (var tenantId in tenants)
                {
                    using var scope = scopes.CreateScope();
                    scope.ServiceProvider.GetRequiredService<TenantContext>().Use(tenantId);
                    var r = await scope.ServiceProvider.GetRequiredService<WifiSync>().SyncAsync(tenantId, ct);
                    if (!r.Ok) log.LogWarning("ExtremeCloud IQ ({Tenant}): {Error}", tenantId, r.Error);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogError(ex, "Falha ao ler as antenas do ExtremeCloud IQ"); }
            try { await Task.Delay(WifiRules.PollInterval, time, ct); } catch (OperationCanceledException) { return; }
        }
    }
}

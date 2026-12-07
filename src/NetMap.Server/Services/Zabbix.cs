using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NetMap.Shared;

namespace NetMap.Server.Services;

public sealed record ZabbixGroup(string GroupId, string Name, int HostCount, Guid? ExistingSiteId, double? Lat, double? Lon);

public sealed record ZabbixHost(string HostId, string Name, string Ip, IReadOnlyList<string> GroupIds,
    DeviceCategory SuggestedCategory, bool SnmpEnabled, string? SnmpCommunity, bool AlreadyImported,
    double? Lat, double? Lon);

public sealed record ZabbixPreview(string Version, IReadOnlyList<ZabbixGroup> Groups, IReadOnlyList<ZabbixHost> Hosts);

/// <summary>Lê grupos e hosts do Zabbix (5.4+) pela API JSON-RPC, somente leitura.</summary>
public sealed class ZabbixClient(IHttpClientFactory http)
{
    public async Task<ZabbixPreview> PreviewAsync(string baseUrl, string token,
        ISet<string> importedHostIds, IReadOnlyDictionary<string, Guid> sitesByGroupId, CancellationToken ct)
    {
        var endpoint = BuildEndpoint(baseUrl);
        using var client = http.CreateClient("zabbix");

        var version = (await CallAsync(client, endpoint, "apiinfo.version", new JsonObject(), null, false, ct))!.GetValue<string>();
        var v = ParseVersion(version);
        var useHeader = v >= new Version(6, 4);
        var groupsParam = v >= new Version(6, 2) ? "selectHostGroups" : "selectGroups";
        var groupsField = v >= new Version(6, 2) ? "hostgroups" : "groups";

        var hostParams = new JsonObject
        {
            ["output"] = new JsonArray("hostid", "host", "name", "status"),
            ["selectInterfaces"] = new JsonArray("ip", "dns", "useip", "type", "main", "details"),
            [groupsParam] = new JsonArray("groupid", "name"),
            ["selectParentTemplates"] = new JsonArray("name"),
            ["selectInventory"] = new JsonArray("location_lat", "location_lon", "type", "model", "location"),
            ["selectMacros"] = new JsonArray("macro", "value"),
        };
        var hosts = (await CallAsync(client, endpoint, "host.get", hostParams, token, useHeader, ct))!.AsArray();

        var groups = new Dictionary<string, (string Name, int Count, List<(double, double)> Coords)>();
        var result = new List<ZabbixHost>();
        foreach (var h in hosts)
        {
            if (h is null) continue;
            var hostId = h["hostid"]!.GetValue<string>();
            var name = h["name"]?.GetValue<string>() ?? h["host"]!.GetValue<string>();
            var ifaces = h["interfaces"]?.AsArray() ?? [];
            var main = ifaces.FirstOrDefault(i => i?["main"]?.ToString() == "1") ?? ifaces.FirstOrDefault();
            var ip = main is null ? "" :
                main["useip"]?.ToString() == "0" ? main["dns"]?.GetValue<string>() ?? "" : main["ip"]?.GetValue<string>() ?? "";
            var snmp = ifaces.FirstOrDefault(i => i?["type"]?.ToString() == "2");
            string? community = null;
            if (snmp?["details"] is JsonObject det && det["community"]?.GetValue<string>() is { } c)
                community = ResolveMacro(c, h["macros"]?.AsArray());

            var templates = (h["parentTemplates"]?.AsArray() ?? []).Select(t => t?["name"]?.GetValue<string>() ?? "").ToList();
            var invType = h["inventory"] is JsonObject inv ? inv["type"]?.GetValue<string>() : null;
            var (lat, lon) = ReadCoords(h["inventory"]);

            var gids = new List<string>();
            foreach (var g in h[groupsField]?.AsArray() ?? [])
            {
                var gid = g!["groupid"]!.GetValue<string>();
                var gname = g["name"]!.GetValue<string>();
                if (IsTechnicalGroup(gname)) continue;
                gids.Add(gid);
                if (!groups.TryGetValue(gid, out var entry)) entry = (gname, 0, []);
                entry.Count++;
                if (lat is not null && lon is not null) entry.Coords.Add((lat.Value, lon.Value));
                groups[gid] = entry;
            }

            result.Add(new ZabbixHost(hostId, name, ip, gids, GuessCategory(name, templates, invType),
                snmp is not null, community, importedHostIds.Contains(hostId), lat, lon));
        }

        var groupList = groups.Select(kv => new ZabbixGroup(kv.Key, kv.Value.Name, kv.Value.Count,
                sitesByGroupId.TryGetValue(kv.Key, out var sid) ? sid : null,
                kv.Value.Coords.Count > 0 ? kv.Value.Coords.Average(c => c.Item1) : null,
                kv.Value.Coords.Count > 0 ? kv.Value.Coords.Average(c => c.Item2) : null))
            .OrderBy(g => g.Name).ToList();
        return new ZabbixPreview(version, groupList, result.OrderBy(h => h.Name).ToList());
    }

    private static Uri BuildEndpoint(string baseUrl)
    {
        var url = baseUrl.Trim().TrimEnd('/');
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "http://" + url;
        if (!url.EndsWith("api_jsonrpc.php", StringComparison.OrdinalIgnoreCase)) url += "/api_jsonrpc.php";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new ZabbixException("Endereço do Zabbix inválido.");
        return uri;
    }

    private static async Task<JsonNode?> CallAsync(HttpClient client, Uri endpoint, string method, JsonObject @params,
        string? token, bool useHeader, CancellationToken ct)
    {
        var body = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = @params, ["id"] = 1 };
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = JsonContent.Create(body) };
        if (token is not null)
        {
            // Zabbix < 6.4 recebe o token no campo "auth"; 6.4+ prefere o cabeçalho Bearer.
            if (useHeader) req.Headers.Authorization = new("Bearer", token);
            else body["auth"] = token;
            req.Content = JsonContent.Create(body);
        }

        HttpResponseMessage res;
        try { res = await client.SendAsync(req, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ZabbixException($"Não foi possível conectar ao Zabbix ({ex.Message}).");
        }
        using (res)
        {
            if (!res.IsSuccessStatusCode) throw new ZabbixException($"O Zabbix respondeu HTTP {(int)res.StatusCode}.");
            JsonNode? json;
            try { json = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)); }
            catch (JsonException) { throw new ZabbixException("A resposta não parece ser da API do Zabbix. Confira o endereço."); }
            if (json?["error"] is { } err)
                throw new ZabbixException($"Zabbix recusou: {err["data"]?.ToString() ?? err["message"]?.ToString()}");
            return json?["result"];
        }
    }

    private static Version ParseVersion(string v)
    {
        var parts = v.Split('.').Take(2).Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        return new Version(parts.ElementAtOrDefault(0), parts.ElementAtOrDefault(1));
    }

    private static string? ResolveMacro(string value, JsonArray? macros)
    {
        if (!value.StartsWith("{$")) return value;
        var m = macros?.FirstOrDefault(x => x?["macro"]?.GetValue<string>() == value)?["value"]?.GetValue<string>();
        return string.IsNullOrEmpty(m) ? null : m; // macro global: não temos acesso — usuário informa depois
    }

    private static (double?, double?) ReadCoords(JsonNode? inv)
    {
        if (inv is not JsonObject o) return (null, null);
        static double? P(string? s) => double.TryParse(s?.Replace(',', '.'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var d) && d != 0 ? d : null;
        return (P(o["location_lat"]?.GetValue<string>()), P(o["location_lon"]?.GetValue<string>()));
    }

    private static bool IsTechnicalGroup(string name) =>
        name.StartsWith("Templates", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Discovered hosts", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Zabbix servers", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sugere a categoria pelo nome do host, templates e tipo de inventário.</summary>
    public static DeviceCategory GuessCategory(string name, IEnumerable<string> templates, string? inventoryType)
    {
        var text = (name + " " + string.Join(" ", templates) + " " + inventoryType).ToLowerInvariant();
        bool Has(params string[] words) => words.Any(text.Contains);

        if (Has("printer", "impressora", "imp-", "laserjet", "lexmark", "ricoh", "kyocera", "brother", "xerox", "epson", "samsung m"))
            return DeviceCategory.Printer;
        if (Has("telefone", "phone", "voip", "yealink", "grandstream", "polycom", "intelbras tip", "sip", "ramal"))
            return DeviceCategory.IpPhone;
        if (Has("link", "wan", "operadora", "isp", "mpls", "embratel", "vivo", "claro", "oi ", "tim "))
            return DeviceCategory.Link;
        if (Has("fortigate", "firewall", "pfsense", "opnsense", "sophos", "mikrotik", "router", "roteador", "rb", "fw-", "gateway"))
            return DeviceCategory.Firewall;
        if (Has("switch", "sw-", "comware", "procurve", "aruba", "catalyst", "cisco ios", "huawei vrp", "tp-link", "d-link", "dell networking"))
            return DeviceCategory.Switch;
        if (Has("access point", "ap-", "unifi", "wifi", "wi-fi", "wlan"))
            return DeviceCategory.AccessPoint;
        if (Has("camera", "câmera", "cftv", "hikvision", "dahua"))
            return DeviceCategory.Camera;
        if (Has("nobreak", "no-break", "ups", "smart-ups", "apc"))
            return DeviceCategory.Ups;
        if (Has("nvr", "dvr", "gravador"))
            return DeviceCategory.Recorder;
        if (Has("storage", "nas", "synology", "qnap"))
            return DeviceCategory.Storage;
        if (Has("pabx", "asterisk", "3cx", "central telef"))
            return DeviceCategory.Pbx;
        if (Has("sat-", "sat ", "nfce", "nfc-e"))
            return DeviceCategory.FiscalSat;
        if (Has("relogio", "relógio", "ponto", "rep-"))
            return DeviceCategory.TimeClock;
        if (Has("catraca", "controle de acesso", "acesso-"))
            return DeviceCategory.AccessControl;
        if (Has("sensor", "temperatura", "temp-"))
            return DeviceCategory.TemperatureSensor;
        if (Has("radio", "rádio", "enlace", "nanostation", "airmax"))
            return DeviceCategory.Radio;
        if (Has("pdv", "checkout"))
            return DeviceCategory.Pos;
        if (Has("balança", "balanca", "toledo", "filizola", "urano", "scale"))
            return DeviceCategory.Scale;
        if (Has("leitor", "barcode", "scanner", "coletor", "honeywell", "datalogic"))
            return DeviceCategory.BarcodeReader;
        if (Has("smart tv", "tv-", "tv ", "televis", "display", "painel led", "digital signage"))
            return DeviceCategory.Tv;
        if (Has("notebook", "laptop", "ultrabook"))
            return DeviceCategory.Notebook;
        if (Has("desktop", "estação", "estacao", "workstation", "pc-", "pdv", "caixa"))
            return DeviceCategory.Desktop;
        if (Has("windows", "linux", "server", "servidor", "srv", "vmware", "esxi", "hyper-v"))
            return DeviceCategory.Server;
        return DeviceCategory.Other;
    }
}

public sealed class ZabbixException(string message) : Exception(message);

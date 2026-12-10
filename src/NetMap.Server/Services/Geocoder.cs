using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NetMap.Server.Services;

/// <summary>Resultado da busca de endereço. <c>City</c>/<c>State</c> (UF) preenchem o cadastro da filial quando vierem.</summary>
/// <c>Approximate</c> = ponto no centro da cidade (a rua não foi achada ou o OpenStreetMap não respondeu).
public sealed record GeoResult(string Label, double Lat, double Lon, string? City = null, string? State = null, bool Approximate = false);

/// <summary>Endereço de um CEP (ViaCEP).</summary>
public sealed record CepInfo(string Cep, string? Street, string? District, string City, string State, string? Ibge = null);

/// <summary>
/// Converte endereço ou CEP em coordenadas, cidade e UF (ViaCEP + OpenStreetMap Nominatim). Se o Nominatim não achar a rua
/// ou não responder (firewall, bloqueio), usa o centro da cidade da tabela embutida de municípios: o ponto sempre aparece.
/// </summary>
public sealed partial class Geocoder(IHttpClientFactory http, ILogger<Geocoder> log)
{
    // Depois de uma falha de conexão com o Nominatim, passa direto para a tabela por alguns minutos (não faz o usuário esperar).
    private static long _nominatimDownUntil;
    internal static TimeSpan NominatimPause = TimeSpan.FromMinutes(5);
    internal static void ResetNominatimPause() => Interlocked.Exchange(ref _nominatimDownUntil, 0);

    [GeneratedRegex(@"^\s*(\d{2})\.?(\d{3})-?(\d{3})\s*$")]
    private static partial Regex CepRegex();

    /// <summary>"49010-000", "49010000" ou "49.010-000" → "49010000".</summary>
    public static bool TryParseCep(string? input, out string digits)
    {
        var m = CepRegex().Match(input ?? "");
        digits = m.Success ? m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value : "";
        return m.Success;
    }

    /// <summary>Endereço do CEP (null = CEP inexistente ou ViaCEP fora do ar).</summary>
    public async Task<CepInfo?> CepAsync(string cep, CancellationToken ct) => (await CepLookupAsync(cep, ct)).Info;

    /// <summary>Endereço do CEP. <c>Unavailable</c> = o servidor não conseguiu falar com o ViaCEP (firewall, sem internet).</summary>
    public async Task<(CepInfo? Info, bool Unavailable)> CepLookupAsync(string cep, CancellationToken ct)
    {
        if (!TryParseCep(cep, out var digits)) return (null, false);
        using var client = http.CreateClient("geo");
        try
        {
            return (ReadViaCep(JsonNode.Parse(await client.GetStringAsync($"https://viacep.com.br/ws/{digits}/json/", ct)), digits), false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning("Falha ao consultar o ViaCEP (viacep.com.br): {Erro}", ex.Message);
            return (null, true);
        }
    }

    internal static CepInfo? ReadViaCep(JsonNode? via, string digits)
    {
        if (via is null || via["erro"] is not null) return null;
        var city = Text(via["localidade"]);
        var uf = Text(via["uf"])?.ToUpperInvariant();
        if (city is null || uf is not { Length: 2 }) return null;
        return new CepInfo($"{digits[..5]}-{digits[5..]}", Text(via["logradouro"]), Text(via["bairro"]), city, uf, Text(via["ibge"]));
    }

    public async Task<IReadOnlyList<GeoResult>> SearchAsync(string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var q = query.Trim();
        using var client = http.CreateClient("geo");

        if (TryParseCep(q, out _) && await CepAsync(q, ct) is { } cep)
        {
            var results = cep.Street is null ? [] : await NominatimAsync(client,
                $"street={Uri.EscapeDataString(cep.Street)}&city={Uri.EscapeDataString(cep.City)}&state={Uri.EscapeDataString(cep.State)}&country=Brasil", ct);
            if (results.Count == 0 && cep.Street is not null)
                results = await NominatimAsync(client, "q=" + Uri.EscapeDataString(string.Join(", ",
                    new[] { cep.Street, cep.District, cep.City, cep.State }.Where(p => !string.IsNullOrWhiteSpace(p)))), ct);
            // Cidade/UF do CEP valem mais que as do mapa (o Nominatim às vezes devolve o bairro ou a região).
            if (results.Count > 0) return results.Select(r => r with { City = cep.City, State = cep.State }).ToList();
            var m = Municipalities.ByIbge(cep.Ibge) ?? Municipalities.ByName(cep.City, cep.State);
            return m is null ? [] : [CityCenter(m)];
        }

        var found = await NominatimAsync(client, "q=" + Uri.EscapeDataString(q), ct);
        if (found.Count > 0) return found;
        // "Rua X, 100, Salvador - BA": sem a rua no mapa, usa o centro da cidade digitada.
        return Municipalities.FindInText(q) is { } city ? [CityCenter(city)] : [];
    }

    internal static GeoResult CityCenter(Municipality m) =>
        new($"{m.Name} - {m.Uf} (centro da cidade)", m.Lat, m.Lon, m.Name, m.Uf, Approximate: true);

    private async Task<IReadOnlyList<GeoResult>> NominatimAsync(HttpClient client, string queryString, CancellationToken ct)
    {
        if (Environment.TickCount64 < Interlocked.Read(ref _nominatimDownUntil)) return [];
        try
        {
            var url = $"https://nominatim.openstreetmap.org/search?format=json&limit=5&countrycodes=br&addressdetails=1&{queryString}";
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            var arr = JsonNode.Parse(await client.GetStringAsync(url, cts.Token))?.AsArray() ?? [];
            return arr.Where(n => n is not null).Select(n =>
            {
                var (city, uf) = ReadNominatimAddress(n!["address"]);
                return new GeoResult(
                    n["display_name"]!.ToString(),
                    double.Parse(n["lat"]!.ToString(), CultureInfo.InvariantCulture),
                    double.Parse(n["lon"]!.ToString(), CultureInfo.InvariantCulture),
                    city, uf);
            }).ToList();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Interlocked.Exchange(ref _nominatimDownUntil, Environment.TickCount64 + (long)NominatimPause.TotalMilliseconds);
            log.LogWarning("Falha ao consultar o OpenStreetMap (nominatim.openstreetmap.org): {Erro}. Usando o centro da cidade por {Min} min.",
                ex.Message, NominatimPause.TotalMinutes);
            return [];
        }
    }

    /// <summary>Cidade (município) e UF do bloco "address" do Nominatim. UF pelo código ISO ("BR-SE") ou pelo nome do estado.</summary>
    internal static (string? City, string? State) ReadNominatimAddress(JsonNode? address)
    {
        if (address is null) return (null, null);
        var city = Text(address["city"]) ?? Text(address["town"]) ?? Text(address["municipality"]) ?? Text(address["village"]);
        string? uf = null;
        if (Text(address["ISO3166-2-lvl4"]) is { } iso && iso.StartsWith("BR-", StringComparison.OrdinalIgnoreCase) && iso.Length == 5)
            uf = iso[3..].ToUpperInvariant();
        else if (Text(address["state"]) is { } state)
            uf = Ufs.GetValueOrDefault(SiteNames.Normalize(state));
        return (city, uf);
    }

    private static string? Text(JsonNode? n) => n?.ToString().Trim() is { Length: > 0 } s ? s : null;

    /// <summary>Nome do estado (sem acento, minúsculo) → UF.</summary>
    private static readonly Dictionary<string, string> Ufs = new()
    {
        ["acre"] = "AC", ["alagoas"] = "AL", ["amapa"] = "AP", ["amazonas"] = "AM", ["bahia"] = "BA", ["ceara"] = "CE",
        ["distrito federal"] = "DF", ["espirito santo"] = "ES", ["goias"] = "GO", ["maranhao"] = "MA", ["mato grosso"] = "MT",
        ["mato grosso do sul"] = "MS", ["minas gerais"] = "MG", ["para"] = "PA", ["paraiba"] = "PB", ["parana"] = "PR",
        ["pernambuco"] = "PE", ["piaui"] = "PI", ["rio de janeiro"] = "RJ", ["rio grande do norte"] = "RN",
        ["rio grande do sul"] = "RS", ["rondonia"] = "RO", ["roraima"] = "RR", ["santa catarina"] = "SC", ["sao paulo"] = "SP",
        ["sergipe"] = "SE", ["tocantins"] = "TO",
    };
}

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NetMap.Server.Services;

/// <summary>Resultado da busca de endereço. <c>City</c>/<c>State</c> (UF) preenchem o cadastro da filial quando vierem.</summary>
public sealed record GeoResult(string Label, double Lat, double Lon, string? City = null, string? State = null);

/// <summary>Endereço de um CEP (ViaCEP).</summary>
public sealed record CepInfo(string Cep, string? Street, string? District, string City, string State);

/// <summary>Converte endereço ou CEP em coordenadas, cidade e UF (ViaCEP + OpenStreetMap Nominatim).</summary>
public sealed partial class Geocoder(IHttpClientFactory http, ILogger<Geocoder> log)
{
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
    public async Task<CepInfo?> CepAsync(string cep, CancellationToken ct)
    {
        if (!TryParseCep(cep, out var digits)) return null;
        using var client = http.CreateClient("geo");
        try
        {
            return ReadViaCep(JsonNode.Parse(await client.GetStringAsync($"https://viacep.com.br/ws/{digits}/json/", ct)), digits);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning(ex, "Falha no ViaCEP");
            return null;
        }
    }

    internal static CepInfo? ReadViaCep(JsonNode? via, string digits)
    {
        if (via is null || via["erro"] is not null) return null;
        var city = Text(via["localidade"]);
        var uf = Text(via["uf"])?.ToUpperInvariant();
        if (city is null || uf is not { Length: 2 }) return null;
        return new CepInfo($"{digits[..5]}-{digits[5..]}", Text(via["logradouro"]), Text(via["bairro"]), city, uf);
    }

    public async Task<IReadOnlyList<GeoResult>> SearchAsync(string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var q = query.Trim();

        if (TryParseCep(q, out _) && await CepAsync(q, ct) is { } cep)
        {
            using var client = http.CreateClient("geo");
            var full = string.Join(", ", new[] { cep.Street, cep.District, cep.City, cep.State }.Where(p => !string.IsNullOrWhiteSpace(p)));
            var results = await NominatimAsync(client, full, ct);
            // Se o logradouro não for encontrado, tenta só a cidade.
            if (results.Count == 0) results = await NominatimAsync(client, $"{cep.City}, {cep.State}", ct);
            // Cidade/UF do CEP valem mais que as do mapa (o Nominatim às vezes devolve o bairro ou a região).
            return results.Select(r => r with { City = cep.City, State = cep.State }).ToList();
        }
        using var c = http.CreateClient("geo");
        return await NominatimAsync(c, q, ct);
    }

    private async Task<IReadOnlyList<GeoResult>> NominatimAsync(HttpClient client, string q, CancellationToken ct)
    {
        try
        {
            var url = $"https://nominatim.openstreetmap.org/search?format=json&limit=5&countrycodes=br&addressdetails=1&q={Uri.EscapeDataString(q)}";
            var arr = JsonNode.Parse(await client.GetStringAsync(url, ct))?.AsArray() ?? [];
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
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning(ex, "Falha no Nominatim");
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

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NetMap.Server.Services;

public sealed record GeoResult(string Label, double Lat, double Lon);

/// <summary>Converte endereço ou CEP em coordenadas (ViaCEP + OpenStreetMap Nominatim).</summary>
public sealed partial class Geocoder(IHttpClientFactory http, ILogger<Geocoder> log)
{
    [GeneratedRegex(@"^\s*(\d{5})-?(\d{3})\s*$")]
    private static partial Regex CepRegex();

    public async Task<IReadOnlyList<GeoResult>> SearchAsync(string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        using var client = http.CreateClient("geo");
        var q = query.Trim();

        var cep = CepRegex().Match(q);
        if (cep.Success)
        {
            try
            {
                var via = JsonNode.Parse(await client.GetStringAsync($"https://viacep.com.br/ws/{cep.Groups[1].Value}{cep.Groups[2].Value}/json/", ct));
                if (via?["erro"] is null && via?["localidade"] is not null)
                {
                    var parts = new[] { via["logradouro"]?.ToString(), via["bairro"]?.ToString(), via["localidade"]?.ToString(), via["uf"]?.ToString() }
                        .Where(p => !string.IsNullOrWhiteSpace(p));
                    q = string.Join(", ", parts);
                    var results = await NominatimAsync(client, q, ct);
                    // Se o logradouro não for encontrado, tenta só a cidade.
                    if (results.Count == 0) results = await NominatimAsync(client, $"{via["localidade"]}, {via["uf"]}", ct);
                    return results;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                log.LogWarning(ex, "Falha no ViaCEP");
            }
        }
        return await NominatimAsync(client, q, ct);
    }

    private async Task<IReadOnlyList<GeoResult>> NominatimAsync(HttpClient client, string q, CancellationToken ct)
    {
        try
        {
            var url = $"https://nominatim.openstreetmap.org/search?format=json&limit=5&countrycodes=br&q={Uri.EscapeDataString(q)}";
            var arr = JsonNode.Parse(await client.GetStringAsync(url, ct))?.AsArray() ?? [];
            return arr.Where(n => n is not null).Select(n => new GeoResult(
                n!["display_name"]!.ToString(),
                double.Parse(n["lat"]!.ToString(), CultureInfo.InvariantCulture),
                double.Parse(n["lon"]!.ToString(), CultureInfo.InvariantCulture))).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning(ex, "Falha no Nominatim");
            return [];
        }
    }
}

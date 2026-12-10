using System.Globalization;
using System.Reflection;

namespace NetMap.Server.Services;

/// <summary>Município do Brasil com a coordenada do centro (tabela embutida, funciona sem internet).</summary>
public sealed record Municipality(string Ibge, string Name, double Lat, double Lon, string Uf);

/// <summary>
/// Tabela dos 5.570 municípios (IBGE) com coordenadas, embutida no servidor (<c>Resources/municipios.csv</c>,
/// fonte kelvins/municipios-brasileiros, licença MIT). Serve de reserva quando o OpenStreetMap não responde ou não acha
/// a rua: o ponto da filial cai no centro da cidade do CEP.
/// </summary>
public static class Municipalities
{
    private static readonly Lazy<(Dictionary<string, Municipality> ByIbge, Dictionary<string, Municipality> ByName)> Data = new(Load);

    public static int Count => Data.Value.ByIbge.Count;

    public static Municipality? ByIbge(string? ibge) =>
        ibge is { Length: 7 } && Data.Value.ByIbge.TryGetValue(ibge, out var m) ? m : null;

    public static Municipality? ByName(string? city, string? uf) =>
        string.IsNullOrWhiteSpace(city) || uf is not { Length: 2 } ? null
            : Data.Value.ByName.GetValueOrDefault(Key(city, uf));

    /// <summary>Procura "Cidade - UF", "Cidade/UF" ou "..., Cidade, UF" no texto digitado (última cidade + UF válidas).</summary>
    public static Municipality? FindInText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split([',', '-', '/', '–'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = parts.Length - 1; i >= 1; i--)
            if (parts[i].Length == 2 && ByName(parts[i - 1], parts[i].ToUpperInvariant()) is { } m) return m;
        return null;
    }

    // "Santa Bárbara d'Oeste" e "santa barbara d oeste" viram a mesma chave.
    private static string Key(string city, string uf) =>
        new string(SiteNames.Normalize(city).Where(char.IsLetterOrDigit).ToArray()) + "|" + uf.ToUpperInvariant();

    private static (Dictionary<string, Municipality>, Dictionary<string, Municipality>) Load()
    {
        var byIbge = new Dictionary<string, Municipality>(5600);
        var byName = new Dictionary<string, Municipality>(5600);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("NetMap.Server.Resources.municipios.csv")
            ?? throw new InvalidOperationException("Tabela de municípios não embutida.");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#') || line.StartsWith("ibge;")) continue;
            var f = line.Split(';');
            if (f.Length < 5) continue;
            var m = new Municipality(f[0], f[1], double.Parse(f[2], CultureInfo.InvariantCulture),
                double.Parse(f[3], CultureInfo.InvariantCulture), f[4]);
            byIbge[m.Ibge] = m;
            byName.TryAdd(Key(m.Name, m.Uf), m);
        }
        return (byIbge, byName);
    }
}

using System.Text.Json.Nodes;
using NetMap.Server.Services;

namespace NetMap.Tests.Server;

/// <summary>CEP/endereço → cidade e UF para preencher o cadastro da filial.</summary>
public class GeocoderTests
{
    [Theory]
    [InlineData("49010-000", "49010000")]
    [InlineData(" 49010000 ", "49010000")]
    [InlineData("49.010-000", "49010000")]
    [InlineData("4901000", null)]
    [InlineData("Av. Ivo do Prado, Aracaju", null)]
    [InlineData("", null)]
    public void Recognizes_cep(string input, string? expected)
    {
        Assert.Equal(expected is not null, Geocoder.TryParseCep(input, out var digits));
        if (expected is not null) Assert.Equal(expected, digits);
    }

    [Fact]
    public void Reads_viacep_answer()
    {
        var via = JsonNode.Parse("""{"cep":"49010-000","logradouro":"Avenida Ivo do Prado","bairro":"Centro","localidade":"Aracaju","uf":"SE"}""");
        var c = Geocoder.ReadViaCep(via, "49010000");
        Assert.NotNull(c);
        Assert.Equal("Aracaju", c.City);
        Assert.Equal("SE", c.State);
        Assert.Equal("Avenida Ivo do Prado", c.Street);
        Assert.Equal("Centro", c.District);
        Assert.Equal("49010-000", c.Cep);
    }

    [Fact]
    public void Unknown_cep_is_null()
    {
        Assert.Null(Geocoder.ReadViaCep(JsonNode.Parse("""{"erro":"true"}"""), "99999999"));
        Assert.Null(Geocoder.ReadViaCep(null, "99999999"));
    }

    [Theory]
    // Nominatim com addressdetails=1: cidade em city/town/village/municipality; UF pelo código ISO ou pelo nome do estado.
    [InlineData("""{"city":"Aracaju","state":"Sergipe","ISO3166-2-lvl4":"BR-SE"}""", "Aracaju", "SE")]
    [InlineData("""{"town":"Simões Filho","state":"Bahia"}""", "Simões Filho", "BA")]
    [InlineData("""{"village":"Itapuã","municipality":"Salvador","state":"Bahia"}""", "Salvador", "BA")]
    [InlineData("""{"city":"Brasília","state":"Distrito Federal"}""", "Brasília", "DF")]
    [InlineData("""{"state":"São Paulo"}""", null, "SP")]
    [InlineData("""{"city":"Lisboa","state":"Lisboa"}""", "Lisboa", null)]
    public void Reads_city_and_uf_from_nominatim(string address, string? city, string? uf)
    {
        var (c, s) = Geocoder.ReadNominatimAddress(JsonNode.Parse(address));
        Assert.Equal(city, c);
        Assert.Equal(uf, s);
    }
}

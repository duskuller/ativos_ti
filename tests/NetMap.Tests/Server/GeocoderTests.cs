using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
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

    // ---------- Tabela de municípios (reserva sem OpenStreetMap) ----------

    [Fact]
    public void Municipality_table_has_every_city()
    {
        Assert.InRange(Municipalities.Count, 5560, 5580);
        var ssa = Municipalities.ByIbge("2927408");
        Assert.NotNull(ssa);
        Assert.Equal("Salvador", ssa.Name);
        Assert.Equal("BA", ssa.Uf);
        Assert.InRange(ssa.Lat, -13.1, -12.8);
    }

    [Theory]
    [InlineData("simoes filho", "BA", "Simões Filho")]
    [InlineData("SANTA BARBARA D OESTE", "SP", "Santa Bárbara d'Oeste")]
    [InlineData("Brasília", "DF", "Brasília")]
    public void Finds_city_by_name_ignoring_accents(string city, string uf, string expected) =>
        Assert.Equal(expected, Municipalities.ByName(city, uf)?.Name);

    [Theory]
    [InlineData("Rua das Flores, 100, Salvador - BA", "Salvador")]
    [InlineData("Av. Ivo do Prado 500 - Aracaju/SE", "Aracaju")]
    [InlineData("Av. Boa Viagem, 1000", null)]
    public void Finds_city_inside_typed_address(string text, string? expected) =>
        Assert.Equal(expected, Municipalities.FindInText(text)?.Name);

    [Fact]
    public void Viacep_ibge_code_is_kept()
    {
        var c = Geocoder.ReadViaCep(JsonNode.Parse("""{"logradouro":"Boulevard das Flores","bairro":"Barbalho","localidade":"Salvador","uf":"BA","ibge":"2927408"}"""), "40301110");
        Assert.Equal("2927408", c!.Ibge);
    }

    [Fact]
    public async Task Cep_falls_back_to_city_center_when_openstreetmap_is_blocked()
    {
        Geocoder.ResetNominatimPause();
        var handler = new FakeHandler(req => req.RequestUri!.Host == "viacep.com.br"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"logradouro":"Boulevard das Flores","bairro":"Barbalho","localidade":"Salvador","uf":"BA","ibge":"2927408"}""", Encoding.UTF8, "application/json") }
            : throw new HttpRequestException("bloqueado pelo firewall"));
        var geo = new Geocoder(new FakeFactory(handler), NullLogger<Geocoder>.Instance);

        var r = Assert.Single(await geo.SearchAsync("40301-110", CancellationToken.None));
        Assert.True(r.Approximate);
        Assert.Equal("Salvador", r.City);
        Assert.Equal("BA", r.State);
        Assert.InRange(r.Lon, -38.7, -38.3);

        // Endereço digitado com "Cidade - UF": também cai no centro da cidade (o Nominatim está em pausa: nem é chamado).
        var calls = handler.Calls;
        var r2 = Assert.Single(await geo.SearchAsync("Rua Chile, 10, Salvador - BA", CancellationToken.None));
        Assert.Equal("Salvador", r2.City);
        Assert.Equal(calls, handler.Calls);
        Geocoder.ResetNominatimPause();
    }

    [Fact]
    public async Task Street_found_on_the_map_wins_over_city_center()
    {
        Geocoder.ResetNominatimPause();
        var handler = new FakeHandler(req => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(req.RequestUri!.Host == "viacep.com.br"
                ? """{"logradouro":"Boulevard das Flores","bairro":"Barbalho","localidade":"Salvador","uf":"BA","ibge":"2927408"}"""
                : """[{"display_name":"Boulevard das Flores, Barbalho, Salvador","lat":"-12.9601","lon":"-38.5005","address":{"city":"Salvador","ISO3166-2-lvl4":"BR-BA"}}]""",
                Encoding.UTF8, "application/json"),
        });
        var geo = new Geocoder(new FakeFactory(handler), NullLogger<Geocoder>.Instance);
        var r = Assert.Single(await geo.SearchAsync("40301110", CancellationToken.None));
        Assert.False(r.Approximate);
        Assert.Equal(-12.9601, r.Lat, 4);
        Assert.Contains("street=Boulevard", handler.LastUrl);
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Calls;
        public string LastUrl = "";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            LastUrl = request.RequestUri!.ToString();
            return Task.FromResult(answer(request));
        }
    }

    private sealed class FakeFactory(HttpMessageHandler h) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(h, disposeHandler: false);
    }
}

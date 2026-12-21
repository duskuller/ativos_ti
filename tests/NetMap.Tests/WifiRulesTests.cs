using NetMap.Shared;

namespace NetMap.Tests;

public class WifiRulesTests
{
    [Theory]
    [InlineData(0, WifiLevel.Normal)]
    [InlineData(20, WifiLevel.Normal)]
    [InlineData(21, WifiLevel.Busy)]
    [InlineData(40, WifiLevel.Busy)]
    [InlineData(41, WifiLevel.Full)]
    public void Faixas_padrao_do_leiaute(int clients, WifiLevel expected) =>
        Assert.Equal(expected, WifiRules.Level(clients));

    [Fact]
    public void Limites_da_antena_mudam_as_faixas_e_invalidos_voltam_ao_padrao()
    {
        Assert.Equal(WifiLevel.Full, WifiRules.Level(11, 5, 10));
        Assert.Equal(WifiLevel.Busy, WifiRules.Level(6, 5, 10));
        Assert.Equal(WifiLevel.Busy, WifiRules.Level(30, 10, 5)); // invertido → padrão 20/40
    }

    [Fact]
    public void Validacao_dos_limites()
    {
        Assert.Null(WifiRules.ValidateThresholds(null, null));
        Assert.Null(WifiRules.ValidateThresholds(15, 30));
        Assert.NotNull(WifiRules.ValidateThresholds(15, null));
        Assert.NotNull(WifiRules.ValidateThresholds(30, 30));
        Assert.NotNull(WifiRules.ValidateThresholds(0, 30));
        Assert.NotNull(WifiRules.ValidateThresholds(10, 5000));
    }

    [Fact]
    public void Posicao_na_planta()
    {
        Assert.True(WifiRules.ValidPosition(null, null));
        Assert.True(WifiRules.ValidPosition(0, 1));
        Assert.False(WifiRules.ValidPosition(0.5, null));
        Assert.False(WifiRules.ValidPosition(1.2, 0.5));
        Assert.False(WifiRules.ValidPosition(double.NaN, 0.5));
    }

    [Fact]
    public void Le_tipo_e_tamanho_de_png_e_jpeg()
    {
        var png = new byte[]
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            0, 0, 0x04, 0xB0, 0, 0, 0x02, 0x58,
        };
        Assert.Equal("image/png", WifiRules.ImageType(png));
        Assert.Equal((1200, 600), WifiRules.ImageSize(png));

        // JPEG mínimo: SOI, APP0 (tamanho 4), SOF0 com altura 300 e largura 800.
        var jpg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00, 0xFF, 0xC0, 0x00, 0x11, 0x08, 0x01, 0x2C, 0x03, 0x20, 0x03, 0, 0, 0, 0 };
        Assert.Equal("image/jpeg", WifiRules.ImageType(jpg));
        Assert.Equal((800, 300), WifiRules.ImageSize(jpg));

        Assert.Null(WifiRules.ImageType("%PDF-1.7"u8));
        Assert.Null(WifiRules.ImageType("<svg"u8));
    }

    [Theory]
    [InlineData("AP-SALAO.empresa.local", "apsalao")]
    [InlineData(" ap salao ", "apsalao")]
    [InlineData("10.20.0.5", "102005")]
    [InlineData(null, "")]
    public void Chave_de_comparacao_do_nome(string? name, string key) => Assert.Equal(key, WifiRules.MatchKey(name));

    [Fact]
    public void Horario_de_pico_faz_media_por_dia_e_hora_no_fuso()
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("America/Fortaleza"); // UTC-3
        // Segunda 2026-12-14: 10h locais = 13h UTC (média 50); 15h locais = 18h UTC (média 20).
        var monday10 = new DateTimeOffset(2026, 12, 14, 13, 0, 0, TimeSpan.Zero);
        var rows = new List<(DateTimeOffset, double)>
        {
            (monday10, 40), (monday10.AddMinutes(5), 60),
            (monday10.AddHours(5), 20),
            (monday10.AddDays(7), 50), // outra segunda, mesma hora
        };
        var p = WifiRules.PeakHours(rows, tz);
        Assert.Equal(1, p.PeakWeekday);
        Assert.Equal(10, p.PeakHour);
        Assert.Equal(50, p.PeakAverage);
        Assert.Equal(60, p.Max[1][10]);
        Assert.Equal(20, p.Average[1][15]);
        Assert.Null(p.Average[0][10]);
        Assert.Equal(50, p.HourAverage[10]);
        Assert.Equal(4, p.Samples);
    }

    [Fact]
    public void Horario_de_pico_sem_dados()
    {
        var p = WifiRules.PeakHours([], TimeZoneInfo.Utc);
        Assert.Null(p.PeakHour);
        Assert.Equal(0, p.Samples);
    }
}

using NetMap.Server.Data;
using NetMap.Server.Services;

namespace NetMap.Tests.Server;

/// <summary>Chave única dos computadores (Configurações → Computadores): vale para o coletor e o acesso remoto.</summary>
public class PcKeyTests
{
    [Fact]
    public void Gera_chave_atp_que_vale_para_coletor_e_acesso_remoto()
    {
        var t = new Tenant { Name = "X" };
        var now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var key = PcKeys.Issue(t, now);

        Assert.StartsWith("atp_", key);
        Assert.Equal(52, key.Length);
        Assert.Equal(Keys.Hash(key), t.CollectorKeyHash);
        Assert.Equal(Keys.Hash(key), t.RemoteKeyHash);
        Assert.Equal(key[..8], t.CollectorKeyPrefix);
        Assert.Equal(key[..8], t.RemoteKeyPrefix);
        Assert.Equal(now, t.CollectorKeyCreatedAt);
        Assert.Equal(now, t.RemoteKeyCreatedAt);
    }

    [Fact]
    public void Trocar_a_chave_invalida_a_anterior_nos_dois()
    {
        var t = new Tenant { Name = "X" };
        var a = PcKeys.Issue(t, DateTimeOffset.UtcNow);
        var b = PcKeys.Issue(t, DateTimeOffset.UtcNow);
        Assert.NotEqual(a, b);
        Assert.NotEqual(Keys.Hash(a), t.CollectorKeyHash);
        Assert.NotEqual(Keys.Hash(a), t.RemoteKeyHash);
    }

    [Theory]
    [InlineData("atp_1234", true)]
    [InlineData("atc_1234", false)]
    [InlineData(null, false)]
    public void Reconhece_chave_unica_pelo_prefixo(string? prefix, bool unified) =>
        Assert.Equal(unified, PcKeys.IsUnified(prefix));
}

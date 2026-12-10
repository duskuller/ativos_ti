using System.Security.Cryptography;
using NetMap.Server.Services;

namespace NetMap.Tests.Server;

/// <summary>Acesso remoto: cookie no formato do MeshCentral, direitos/consentimento e validação das opções.</summary>
public class RemoteRulesTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-10T12:00:00Z");
    private static byte[] NewKey() => RandomNumberGenerator.GetBytes(80);

    [Fact]
    public void Encode_RoundTrip_ComChaveDe80Bytes()
    {
        var key = NewKey();
        var cookie = MeshCookie.Encode(new Dictionary<string, object?> { ["u"] = "user//ativosti-svc", ["a"] = 3 }, key, Now);
        var o = MeshCookie.Decode(cookie, key);
        Assert.NotNull(o);
        Assert.Equal("user//ativosti-svc", (string?)o!["u"]);
        Assert.Equal(3, (int)o["a"]!);
        Assert.Equal(Now.ToUnixTimeSeconds(), (long)o["time"]!);
    }

    [Fact]
    public void Encode_UsaAlfabetoDoMeshCentral()
    {
        var key = NewKey();
        for (var i = 0; i < 50; i++)
        {
            var c = MeshCookie.Encode(new Dictionary<string, object?> { ["u"] = "user//x" + i, ["a"] = 3, ["once"] = Guid.NewGuid().ToString("N") }, key, Now);
            Assert.DoesNotContain('+', c);
            Assert.DoesNotContain('/', c);
        }
    }

    [Fact]
    public void Encode_ComChaveErrada_DecodeNulo()
    {
        var cookie = MeshCookie.Encode(new Dictionary<string, object?> { ["u"] = "user//a", ["a"] = 3 }, NewKey(), Now);
        Assert.Null(MeshCookie.Decode(cookie, NewKey()));
        Assert.Null(MeshCookie.Decode("lixo", NewKey()));
    }

    [Fact]
    public void ConsentFlags_FaixaSempreLigada()
    {
        Assert.Equal(64, MeshRights.ConsentFlags(false) & 64);
        Assert.Equal(64, MeshRights.ConsentFlags(true) & 64);
        Assert.Equal(8, MeshRights.ConsentFlags(true) & 8);
        Assert.Equal(0, MeshRights.ConsentFlags(false) & 8);
    }

    [Fact]
    public void ForTechnician_SemArquivos_TemNoFiles()
    {
        var sem = MeshRights.ForTechnician(allowFiles: false);
        var com = MeshRights.ForTechnician(allowFiles: true);
        Assert.Equal(MeshRights.RemoteControl, sem & MeshRights.RemoteControl);
        Assert.Equal(MeshRights.NoFiles, sem & MeshRights.NoFiles);
        Assert.Equal(0, com & MeshRights.NoFiles);
        Assert.Equal(MeshRights.NoTerminal, com & MeshRights.NoTerminal);
        Assert.Equal(0, sem & MeshRights.EditMesh); // técnico nunca administra o grupo
    }

    [Fact]
    public void Options_ChaveCurta_NaoUtilizavel()
    {
        var o = new RemoteOptions { Enabled = true, PublicUrl = "https://srv:4430", LoginKeyHex = "abcd" };
        Assert.False(o.IsUsable(out var motivo));
        Assert.Contains("LoginKeyHex", motivo);

        var ok = new RemoteOptions { Enabled = true, PublicUrl = "https://srv:4430", LoginKeyHex = Convert.ToHexString(NewKey()) };
        Assert.True(ok.IsUsable(out _));
        Assert.Equal(80, ok.Key.Length);

        Assert.False(new RemoteOptions { Enabled = false }.IsUsable(out _));
        Assert.False(new RemoteOptions { Enabled = true, LoginKeyHex = Convert.ToHexString(NewKey()) }.IsUsable(out var m2));
        Assert.Contains("PublicUrl", m2);
    }

    [Theory]
    [InlineData("wss://127.0.0.1:4430", true)]
    [InlineData("wss://localhost:4430", true)]
    [InlineData("wss://[::1]:4430", true)]
    [InlineData("wss://servidor.empresa.local:4430", false)]
    public void Certificado_SoIgnoradoEmLoopback(string url, bool ignora)
        => Assert.Equal(ignora, new RemoteOptions { InternalUrl = url }.TrustAnyCertificate);
}

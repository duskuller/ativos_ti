using System.Security.Cryptography;
using System.Text;
using NetMap.Server.Services;

namespace NetMap.Tests;

/// <summary>Verificação da licença (opção simples): assinatura, vencimento e recusa de falsificações.</summary>
public class LicenseTests
{
    private static readonly DateTime Hoje = new(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);

    // Cria uma licença no mesmo formato da ferramenta do dono (payload "AT1|AAAA-MM-DD", assinado).
    private static string Criar(RSA chave, DateTime vencUtc)
    {
        var bytes = Encoding.UTF8.GetBytes($"AT1|{vencUtc:yyyy-MM-dd}");
        var sig = chave.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return B64(bytes) + "." + B64(sig);
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [Fact]
    public void Licenca_valida_nao_trava()
    {
        using var dono = RSA.Create(2048);
        var lic = Criar(dono, Hoje.AddDays(45));
        var (locked, _) = LicenseFormat.Evaluate(lic, Pub(dono), Hoje);
        Assert.False(locked);
    }

    [Fact]
    public void Licenca_vence_hoje_ainda_vale_amanha_trava()
    {
        using var dono = RSA.Create(2048);
        var lic = Criar(dono, Hoje); // vence hoje
        Assert.False(LicenseFormat.Evaluate(lic, Pub(dono), Hoje).Locked);               // no dia: ainda vale
        Assert.True(LicenseFormat.Evaluate(lic, Pub(dono), Hoje.AddDays(1)).Locked);     // dia seguinte: trava
    }

    [Fact]
    public void Sem_arquivo_trava()
    {
        using var dono = RSA.Create(2048);
        Assert.True(LicenseFormat.Evaluate(null, Pub(dono), Hoje).Locked);
        Assert.True(LicenseFormat.Evaluate("   ", Pub(dono), Hoje).Locked);
    }

    [Fact]
    public void Texto_invalido_trava()
    {
        using var dono = RSA.Create(2048);
        Assert.True(LicenseFormat.Evaluate("qualquer coisa", Pub(dono), Hoje).Locked);
        Assert.True(LicenseFormat.Evaluate("abc.def", Pub(dono), Hoje).Locked);
    }

    [Fact]
    public void Licenca_adulterada_trava()
    {
        using var dono = RSA.Create(2048);
        var lic = Criar(dono, Hoje.AddDays(45));
        var partes = lic.Split('.');
        var ad = partes[0][..^1] + (partes[0][^1] == 'A' ? 'B' : 'A') + "." + partes[1];
        Assert.True(LicenseFormat.Evaluate(ad, Pub(dono), Hoje).Locked);
    }

    [Fact]
    public void Licenca_de_outra_chave_trava()
    {
        using var dono = RSA.Create(2048);
        using var impostor = RSA.Create(2048);
        var falsa = Criar(impostor, Hoje.AddDays(999));
        Assert.True(LicenseFormat.Evaluate(falsa, Pub(dono), Hoje).Locked);
    }

    [Fact]
    public void A_chave_publica_embutida_e_valida()
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(LicensePublicKey.Base64), out _);
        Assert.Equal(2048, rsa.KeySize);
    }

    [Fact]
    public void Estado_le_o_arquivo_e_respeita_o_IIS()
    {
        using var dono = RSA.Create(2048);
        var dir = Directory.CreateTempSubdirectory().FullName;
        var arq = Path.Combine(dir, "licenca.key");
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger<LicenseState>.Instance;

        // Fora do IIS: nunca trava, mesmo sem arquivo.
        Assert.False(new LicenseState(arq, Pub(dono), enforced: false, log).IsLocked());

        // No IIS, sem arquivo: trava.
        Assert.True(new LicenseState(arq, Pub(dono), enforced: true, log).IsLocked());

        // No IIS, com licença válida no arquivo: libera.
        File.WriteAllText(arq, Criar(dono, DateTime.UtcNow.Date.AddDays(45)));
        Assert.False(new LicenseState(arq, Pub(dono), enforced: true, log).IsLocked());

        // No IIS, arquivo com lixo: trava.
        File.WriteAllText(arq, "lixo");
        Assert.True(new LicenseState(arq, Pub(dono), enforced: true, log).IsLocked());

        Directory.Delete(dir, true);
    }

    // Reimporta só a parte pública (como o servidor faz).
    private static RSA Pub(RSA dono)
    {
        var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(dono.ExportSubjectPublicKeyInfo(), out _);
        return rsa;
    }
}

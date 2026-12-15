using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Agent;
using NetMap.Server.Data;
using NetMap.Server.Endpoints;
using NetMap.Server.Services;

namespace NetMap.Tests.Server;

/// <summary>Itens aprovados da revisão de segurança: LDAPS, SMTP explícito, admin local, chaves com certificado etc.</summary>
public class SecurityRound3Tests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    // ---------- SMTP ----------
    [Theory]
    [InlineData(SmtpSecurity.None, true, 587, SmtpSecurity.None)]          // escolhido explicitamente
    [InlineData(SmtpSecurity.SslOnConnect, true, 587, SmtpSecurity.SslOnConnect)]
    [InlineData(null, true, 587, SmtpSecurity.StartTls)]                  // dado antigo: UseStartTls=true
    [InlineData(null, true, 465, SmtpSecurity.StartTls)]
    [InlineData(null, false, 465, SmtpSecurity.SslOnConnect)]             // antigo false + 465 = TLS direto
    [InlineData(null, false, 25, SmtpSecurity.StartTls)]                  // antigo false: nunca texto puro automático
    [InlineData(null, false, 587, SmtpSecurity.StartTls)]
    public void Smtp_security_is_explicit_and_backward_compatible(SmtpSecurity? stored, bool useStartTls, int port, SmtpSecurity expected) =>
        Assert.Equal(expected, SmtpRules.Effective(stored, useStartTls, port));

    [Fact]
    public void Smtp_never_uses_mailkit_auto()
    {
        foreach (var s in Enum.GetValues<SmtpSecurity>())
            Assert.NotEqual(SecureSocketOptions.Auto, SmtpRules.ToMailKit(s));
        Assert.Equal(SecureSocketOptions.None, SmtpRules.ToMailKit(SmtpSecurity.None));
        Assert.Equal(SecureSocketOptions.SslOnConnect, SmtpRules.ToMailKit(SmtpSecurity.SslOnConnect));
    }

    [Theory]
    [InlineData("", false, "587", SmtpSecurity.StartTls)]       // compose com SMTP_SECURITY vazio
    [InlineData("SslOnConnect", true, "465", SmtpSecurity.SslOnConnect)]
    [InlineData(null, false, "465", SmtpSecurity.SslOnConnect)]
    public void Smtp_appsettings_binding(string? security, bool useStartTls, string port, SmtpSecurity expected)
    {
        var dict = new Dictionary<string, string?> { ["Smtp:Port"] = port, ["Smtp:UseStartTls"] = useStartTls.ToString() };
        if (security is not null) dict["Smtp:Security"] = security;
        var opt = new ConfigurationBuilder().AddInMemoryCollection(dict).Build().GetSection("Smtp").Get<SmtpOptions>()!;
        Assert.Equal(expected, opt.EffectiveSecurity);
    }

    // ---------- Teams ----------
    [Theory]
    [InlineData("Impressora [clique](http://mal.example)", @"Impressora \[clique\](http://mal.example)")]
    [InlineData("**negrito** _it_ `code` ~x~", @"\*\*negrito\*\* \_it\_ \`code\` \~x\~")]
    [InlineData("Filial 10.2.1.1 - Caixa 01", "Filial 10.2.1.1 - Caixa 01")]
    [InlineData(@"a\b", @"a\\b")]
    public void Teams_card_text_escapes_markdown(string input, string expected) => Assert.Equal(expected, TeamsSender.Md(input));

    // ---------- AD ----------
    [Fact]
    public void New_ad_config_defaults_to_ldaps()
    {
        var d = new DirectorySettings();
        Assert.True(d.UseSsl);
        Assert.Equal(636, d.Port);
    }

    [Theory]
    [InlineData(@"EMPRESA\Joao")]
    [InlineData("joao@empresa.local")]
    [InlineData("JOAO")]
    [InlineData(" joao ")]
    public void Ad_lockout_counts_the_account_not_the_typed_text(string login)
    {
        var d = new DirectorySettings { TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111"), Domain = "empresa.local" };
        Assert.Equal("loginfail|ad|11111111-1111-1111-1111-111111111111|joao", DirectoryRules.LockoutKey(d, login));
    }

    [Fact]
    public async Task Ad_user_email_collision_never_fails()
    {
        if (fx.ConnectionString is null) return;
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "E" };
        db.Tenants.Add(t);
        var dom = $"d{Guid.NewGuid():N}"[..10] + ".local";
        // Ocupa o e-mail do AD, o usuario@dominio e o usuario@dominio.ad.
        foreach (var e in new[] { $"maria@{dom}x", $"maria@{dom}", $"maria@{dom}.ad" })
            db.Users.Add(new User { TenantId = t.Id, Email = e, Name = "x", PasswordHash = "x" });
        await db.SaveChangesAsync();

        Assert.Equal($"jose@{dom}", await DirectoryRules.FreeEmailAsync(db, null, "jose", dom));
        var email = await DirectoryRules.FreeEmailAsync(db, $"maria@{dom}x", "maria", dom);
        Assert.StartsWith("maria.", email);
        Assert.EndsWith($"@{dom}.ad", email);
        Assert.False(db.Users.Any(u => u.Email == email));
    }

    // ---------- Último administrador local ----------
    private IServiceScope Scope(Guid tenant)
    {
        var scope = fx.Services!.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Use(tenant);
        return scope;
    }

    [Fact]
    public async Task Last_local_admin_cannot_be_removed_even_with_ad_admins()
    {
        if (fx.ConnectionString is null) return;
        var t = new Tenant { Name = "F" };
        User local1, ad1;
        using (var s = fx.Services!.CreateScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            db.Tenants.Add(t);
            local1 = new User { TenantId = t.Id, Email = $"{Guid.NewGuid():N}@f.local", Name = "l1", PasswordHash = "x", Role = UserRole.Admin };
            ad1 = new User { TenantId = t.Id, Email = $"{Guid.NewGuid():N}@f.local", Name = "a1", Role = UserRole.Admin,
                Source = UserSource.Directory, Username = "a1" };
            db.Users.AddRange(local1, ad1);
            await db.SaveChangesAsync();
        }

        using (var s = Scope(t.Id))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            // Único admin local: não pode sair, mesmo havendo um admin do AD.
            Assert.Equal(AdminEndpoints.LastLocalAdminMessage, await AdminEndpoints.AdminRemovalProblemAsync(db, local1));
            // O admin do AD pode sair (sobra o local).
            Assert.Null(await AdminEndpoints.AdminRemovalProblemAsync(db, ad1));
        }

        using (var s = fx.Services!.CreateScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            db.Users.Add(new User { TenantId = t.Id, Email = $"{Guid.NewGuid():N}@f.local", Name = "l2", PasswordHash = "x", Role = UserRole.Admin });
            // Admin local INATIVO não conta.
            db.Users.Add(new User { TenantId = t.Id, Email = $"{Guid.NewGuid():N}@f.local", Name = "l3", PasswordHash = "x", Role = UserRole.Admin, Active = false });
            await db.SaveChangesAsync();
        }
        using (var s = Scope(t.Id))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            Assert.Null(await AdminEndpoints.AdminRemovalProblemAsync(db, local1)); // sobra o l2
        }
    }

    [Fact]
    public async Task Last_admin_overall_still_protected_when_only_ad_admins_exist()
    {
        if (fx.ConnectionString is null) return;
        var t = new Tenant { Name = "G" };
        User ad1;
        using (var s = fx.Services!.CreateScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            db.Tenants.Add(t);
            ad1 = new User { TenantId = t.Id, Email = $"{Guid.NewGuid():N}@g.local", Name = "a1", Role = UserRole.Admin,
                Source = UserSource.Directory, Username = "a1" };
            db.Users.Add(ad1);
            await db.SaveChangesAsync();
        }
        using var sc = Scope(t.Id);
        Assert.Equal(AdminEndpoints.LastAdminMessage,
            await AdminEndpoints.AdminRemovalProblemAsync(sc.ServiceProvider.GetRequiredService<AppDb>(), ad1));
    }

    // ---------- Chaves do Data Protection ----------
    [Fact]
    public void Key_protection_is_off_when_not_configured() => Assert.Null(KeyProtection.Load(new SecurityOptions()));

    [Fact]
    public void Key_protection_loads_a_pfx()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=AtivosTI chaves (teste)", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var path = Path.Combine(Path.GetTempPath(), $"ativosti-test-{Guid.NewGuid():N}.pfx");
        File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx, "s3nha"));
        try
        {
            using var loaded = KeyProtection.Load(new SecurityOptions { KeyProtectionCertificatePath = path, KeyProtectionCertificatePassword = "s3nha" });
            Assert.NotNull(loaded);
            Assert.True(loaded!.HasPrivateKey);
            Assert.Equal(cert.Thumbprint, loaded.Thumbprint);
            Assert.ThrowsAny<CryptographicException>(() =>
                KeyProtection.Load(new SecurityOptions { KeyProtectionCertificatePath = path, KeyProtectionCertificatePassword = "errada" }));
        }
        finally { File.Delete(path); }
    }

    // ---------- Agente por http ----------
    [Theory]
    [InlineData("http://ativosti.empresa.local", true)]
    [InlineData("http://10.0.0.5:8080/", true)]
    [InlineData("https://ativosti.empresa.local", false)]
    [InlineData("http://localhost:5080", false)]
    [InlineData("http://127.0.0.1", false)]
    [InlineData("http://[::1]:5080", false)]
    [InlineData("", false)]
    public void Agent_warns_about_plain_http(string url, bool insecure) => Assert.Equal(insecure, TransportSecurity.IsInsecure(url));

    [Theory]
    [InlineData("", "nmk_abc", true)]
    [InlineData("https://ativosti.empresa.local", "nmk_abc", true)]
    [InlineData("ativosti.exemplo.com.br", "nmk_abc", true)]
    [InlineData("http://ativosti.exemplo.com.br", "", true)]
    [InlineData("http://ativosti.exemplo.com.br", "'nmk_abc", true)]
    [InlineData("http://ativosti.exemplo.com.br", "nmk_abc", false)]
    public void Agent_reports_unconfigured_or_example_settings(string url, string key, bool problem) =>
        Assert.Equal(problem, TransportSecurity.ConfigProblem(new NetMap.Agent.AgentOptions { ServerUrl = url, Key = key }) is not null);
}

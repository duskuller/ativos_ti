using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NetMap.Server.Data;
using NetMap.Server.Endpoints;
using NetMap.Server.Services;

namespace NetMap.Tests.Server;

/// <summary>Correções da 2ª revisão de segurança (AD, SMTP, troca de senha obrigatória).</summary>
public class SecurityReviewTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    [Theory]
    [InlineData("/api/dashboard", true)]
    [InlineData("/api/users", true)]
    [InlineData("/hubs/status", true)]
    [InlineData("/api/auth/me", false)]
    [InlineData("/api/auth/password", false)]
    [InlineData("/api/auth/logout", false)]
    [InlineData("/api/branding", false)]
    [InlineData("/api/branding/logo", false)]
    [InlineData("/api/agent/report", false)]
    [InlineData("/", false)]
    [InlineData("/minha-senha", false)]
    public void Forced_password_change_blocks_the_api_except_auth(string path, bool applies) =>
        Assert.Equal(applies, PasswordChangeGate.AppliesTo(new PathString(path)));

    [Theory]
    [InlineData("127.0.0.1", false, true)]
    [InlineData("10.1.2.3", false, true)]
    [InlineData("10.1.2.3", true, false)]
    [InlineData("169.254.169.254", true, true)] // metadados da nuvem: sempre bloqueado
    [InlineData("8.8.8.8", false, false)]
    public async Task Resolve_allowed_applies_the_outbound_policy(string host, bool allowPrivate, bool blocked)
    {
        var r = await OutboundGuard.ResolveAllowedAsync(host, allowPrivate, CancellationToken.None);
        Assert.Equal(blocked, r is null);
    }

    private static EmailSender Email(bool allowPrivate) => new(
        new ConfigurationBuilder().Build(), null!, new SecretBox(new EphemeralDataProtectionProvider()),
        Options.Create(new SecurityOptions { AllowPrivateOutbound = allowPrivate }));

    private static OutgoingMessage Msg() => new("t",
        [new NotifyEvent(Guid.NewGuid(), NotifyKind.LinkUp, "", "t", "d", DateTimeOffset.UtcNow)]);

    [Fact]
    public async Task Smtp_from_the_screen_cannot_reach_the_internal_network_in_saas()
    {
        var opt = new SmtpOptions { Host = "127.0.0.1", Port = 25, FromTenant = true };
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Email(allowPrivate: false).SendWithAsync(opt, "a@b.com", Msg(), CancellationToken.None));
        Assert.Contains("AllowPrivateOutbound", ex.Message);
    }

    [Fact]
    public async Task Smtp_from_the_screen_never_reaches_cloud_metadata()
    {
        var opt = new SmtpOptions { Host = "169.254.169.254", Port = 25, FromTenant = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Email(allowPrivate: true).SendWithAsync(opt, "a@b.com", Msg(), CancellationToken.None));
    }

    [Fact]
    public async Task Ldap_host_is_checked_by_the_outbound_policy()
    {
        var auth = new LdapDirectoryAuthenticator(NullLogger<LdapDirectoryAuthenticator>.Instance,
            Options.Create(new SecurityOptions { AllowPrivateOutbound = false }));
        var d = new DirectorySettings { Enabled = true, Host = "10.0.0.5", Port = 389, Domain = "empresa.local" };
        var r = await auth.AuthenticateAsync(d, "joao", "x", CancellationToken.None);
        Assert.Equal(DirectoryResult.Error, r.Result);
        Assert.Contains("AllowPrivateOutbound", r.Message);
    }

    [Fact]
    public async Task Ad_domain_cannot_be_claimed_by_two_companies()
    {
        if (fx.ConnectionString is null) return;
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var a = new Tenant { Name = "A" };
        var b = new Tenant { Name = "B" };
        db.Tenants.AddRange(a, b);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        db.DirectorySettings.Add(new DirectorySettings
        {
            TenantId = a.Id, Enabled = true, Host = "dc01", Domain = $"a{suffix}.local", NetbiosName = $"A{suffix}".ToUpperInvariant(),
        });
        await db.SaveChangesAsync();

        var sameDomain = new DirectorySettings { TenantId = b.Id, Enabled = true, Domain = $"a{suffix}.local" };
        var sameNetbios = new DirectorySettings { TenantId = b.Id, Enabled = true, Domain = "outro.local", NetbiosName = $"A{suffix}".ToUpperInvariant() };
        var other = new DirectorySettings { TenantId = b.Id, Enabled = true, Domain = $"b{suffix}.local" };
        var ownTenant = new DirectorySettings { TenantId = a.Id, Enabled = true, Domain = $"a{suffix}.local" };
        Assert.True(await AdminEndpoints.DirectoryDomainTakenAsync(db, sameDomain));
        Assert.True(await AdminEndpoints.DirectoryDomainTakenAsync(db, sameNetbios));
        Assert.False(await AdminEndpoints.DirectoryDomainTakenAsync(db, other));
        Assert.False(await AdminEndpoints.DirectoryDomainTakenAsync(db, ownTenant));
    }

    [Fact]
    public async Task Must_change_password_is_read_from_the_database()
    {
        if (fx.ConnectionString is null) return;
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "C" };
        db.Tenants.Add(t);
        var u = new User { TenantId = t.Id, Email = $"{Guid.NewGuid():N}@c.local", Name = "u", PasswordHash = "x", MustChangePassword = true };
        db.Users.Add(u);
        await db.SaveChangesAsync();
        Assert.True(await PasswordChangeGate.MustChangeAsync(db, u.Id));
        Assert.False(await PasswordChangeGate.MustChangeAsync(db, Guid.NewGuid()));
    }
}

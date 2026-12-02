using NetMap.Server.Data;
using NetMap.Server.Endpoints;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

public class DirectoryAndAdminTests
{
    private static DirectorySettings Ad() => new()
    {
        Enabled = true, Host = "dc01.empresa.local", Domain = "empresa.local", NetbiosName = "EMPRESA",
        AdminGroup = "TI-Admins", ViewerGroup = "TI-Leitura",
    };

    [Theory]
    [InlineData(@"EMPRESA\joao", "EMPRESA", "joao")]
    [InlineData("joao@empresa.local", "empresa.local", "joao")]
    [InlineData("joao", null, "joao")]
    public void Splits_login(string input, string? domain, string user) =>
        Assert.Equal((domain, user), DirectoryRules.Split(input));

    [Fact]
    public void Matches_domain_by_dns_or_netbios()
    {
        Assert.True(DirectoryRules.Matches(Ad(), "EMPRESA"));
        Assert.True(DirectoryRules.Matches(Ad(), "Empresa.Local"));
        Assert.True(DirectoryRules.Matches(Ad(), null));
        Assert.False(DirectoryRules.Matches(Ad(), "outra.local"));
    }

    [Fact]
    public void Base_dn_comes_from_domain() => Assert.Equal("DC=empresa,DC=local", DirectoryRules.BaseDnOf(Ad()));

    [Fact]
    public void Role_follows_ad_groups()
    {
        var admin = new[] { "CN=TI-Admins,OU=Grupos,DC=empresa,DC=local" };
        var viewer = new[] { "CN=TI-Leitura,OU=Grupos,DC=empresa,DC=local" };
        var none = new[] { "CN=Financeiro,OU=Grupos,DC=empresa,DC=local" };
        Assert.Equal(UserRole.Admin, DirectoryRules.RoleFor(Ad(), admin));
        Assert.Equal(UserRole.Viewer, DirectoryRules.RoleFor(Ad(), viewer));
        Assert.Null(DirectoryRules.RoleFor(Ad(), none));
        var open = Ad(); open.ViewerGroup = null; // sem grupo de visualização: qualquer usuário do domínio vê
        Assert.Equal(UserRole.Viewer, DirectoryRules.RoleFor(open, none));
        var byDn = Ad(); byDn.AdminGroup = "CN=TI-Admins,OU=Grupos,DC=empresa,DC=local";
        Assert.Equal(UserRole.Admin, DirectoryRules.RoleFor(byDn, admin));
    }

    [Fact]
    public void Ldap_filter_values_are_escaped() => Assert.Equal(@"a\2a\28b\29\5c", DirectoryRules.Escape(@"a*(b)\"));

    [Fact]
    public void Logo_is_checked_by_content_not_by_name()
    {
        Assert.Equal("image/png", AdminEndpoints.SniffImage([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
        Assert.Equal("image/jpeg", AdminEndpoints.SniffImage([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Null(AdminEndpoints.SniffImage("<svg onload=alert(1)>"u8.ToArray()));
    }

    [Fact]
    public void Scan_suggests_friendly_names()
    {
        Assert.Equal("IMP-RECEPCAO", AdminEndpoints.SuggestName(new DiscoveredHost("10.2.1.50", "IMP-RECEPCAO.empresa.local", 3, [9100], null, null, DeviceCategory.Printer)));
        Assert.Equal("Impressora 51", AdminEndpoints.SuggestName(new DiscoveredHost("10.2.1.51", null, 3, [9100], null, null, DeviceCategory.Printer)));
        Assert.Equal("10.2.1.60", AdminEndpoints.SuggestName(new DiscoveredHost("10.2.1.60", null, 3, [80], null, null, DeviceCategory.Other)));
    }
}

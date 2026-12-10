using NetMap.Shared;

namespace NetMap.Tests;

/// <summary>Regras do coletor de SO/atualizações: classificação, contagem, rótulo do SO e nome da máquina.</summary>
public class InventoryRulesTests
{
    [Theory]
    [InlineData("2024-12 Atualização Cumulativa para Windows 11 (KB5048685)", "Security Updates", null, false, UpdateKind.Security, true)]
    [InlineData("Atualização de Segurança (sem categoria)", null, "Important", false, UpdateKind.Security, true)]
    [InlineData("Intel - System - 10.1.1.44", "Drivers", null, true, UpdateKind.Driver, false)]
    [InlineData("Atualização de Inteligência de Segurança para Microsoft Defender (KB2267602)", "Definition Updates", "Critical", false, UpdateKind.Definition, false)]
    [InlineData("Atualização de Segurança para o Microsoft Office 2016 (KB5002623)", "Security Updates", "Important", false, UpdateKind.Office, true)]
    [InlineData("Atualização para Microsoft 365 Apps", "Microsoft 365 Apps", null, false, UpdateKind.Office, false)]
    [InlineData("Atualização Dinâmica", "Critical Updates", null, false, UpdateKind.Critical, false)]
    [InlineData("Windows 11, versão 24H2", "Upgrades", null, false, UpdateKind.Feature, false)]
    [InlineData("Ferramenta de Remoção de Software Mal-Intencionado", "Update Rollups", null, false, UpdateKind.Other, false)]
    public void Classifies_windows_update_items(string title, string? category, string? severity, bool driver, UpdateKind kind, bool security)
    {
        var u = InventoryRules.Classify(new RawUpdate(title, null, category is null ? null : [category], severity, driver));
        Assert.Equal(kind, u.Kind);
        Assert.Equal(security, u.IsSecurity);
    }

    [Fact]
    public void Count_ignores_antivirus_definitions_and_adds_programs()
    {
        var updates = new[]
        {
            InventoryRules.Classify(new RawUpdate("Cumulativa", Categories: ["Security Updates"])),
            InventoryRules.Classify(new RawUpdate("Driver", IsDriver: true)),
            InventoryRules.Classify(new RawUpdate("Defender", Categories: ["Definition Updates"])),
        };
        var (pending, security, apps) = InventoryRules.Count(updates, [new AppUpdate("Google Chrome"), new AppUpdate("7-Zip")]);
        Assert.Equal(4, pending);
        Assert.Equal(1, security);
        Assert.Equal(2, apps);
        Assert.Equal((2, 1, 0), InventoryRules.Count(updates, null));
    }

    [Theory]
    [InlineData("Microsoft Windows 11 Pro", "23H2", "Windows 11 Pro 23H2")]
    [InlineData("Microsoft Windows Server 2019 Standard", null, "Windows Server 2019 Standard")]
    [InlineData("Microsoft Windows 10 Pro 22H2", "22H2", "Windows 10 Pro 22H2")]
    [InlineData(null, "23H2", null)]
    public void Builds_os_label(string? caption, string? display, string? expected) =>
        Assert.Equal(expected, InventoryRules.OsLabel(new OsInfo(caption, DisplayVersion: display)));

    [Theory]
    [InlineData("pc-financeiro01.empresa.local", "PC-FINANCEIRO01")]
    [InlineData(" PC-02 ", "PC-02")]
    [InlineData("10.0.0.5", "10.0.0.5")]
    public void Normalizes_host(string input, string expected) => Assert.Equal(expected, InventoryRules.NormalizeHost(input));

    [Fact]
    public void Data_older_than_three_days_is_stale()
    {
        var now = DateTimeOffset.Parse("2026-12-10T12:00:00Z");
        Assert.False(InventoryRules.IsStale(now.AddDays(-2), now));
        Assert.True(InventoryRules.IsStale(now.AddDays(-3).AddMinutes(-1), now));
    }
}

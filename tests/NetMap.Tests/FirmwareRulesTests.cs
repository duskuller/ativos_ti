using NetMap.Shared;
using Xunit;

namespace NetMap.Tests;

public class FirmwareRulesTests
{
    [Theory]
    [InlineData("Cisco IOS Software, C2960X Software (C2960X-UNIVERSALK9-M), Version 15.2(4)E10, RELEASE SOFTWARE (fc2)", "15.2(4)E10")]
    [InlineData("RouterOS RB750Gr3", null)]
    [InlineData("RouterOS 6.49.10 (long-term) on RB750Gr3", "6.49.10")]
    [InlineData("Linux 2.6.32.71 #1 Fri Jan 1 XW.ar934x.v6.3.11.33396.230425.1742", "6.3.11.33396.230425.1742")]
    [InlineData("HPE OfficeConnect Switch 1920S 24G 2SFP JL381A, PD.02.14", "02.14")]
    [InlineData("Ubiquiti UniFi UAP-AC-Pro 6.6.77.15382", "6.6.77.15382")]
    [InlineData("Intelbras SG 2404 MR firmware: 2.1.4", "2.1.4")]
    [InlineData("", null)]
    public void ExtractVersion(string descr, string? expected) => Assert.Equal(expected, FirmwareRules.ExtractVersion(descr));

    [Theory]
    [InlineData("6.49.10", "6.49.8", 1)]
    [InlineData("6.49.8", "6.49.10", -1)]
    [InlineData("15.2(7)E8", "15.2(4)E10", 1)]
    [InlineData("v8.7.11", "8.7.11", 0)]   // "v" do começo não conta
    [InlineData("2.1.4", "2.1.4", 0)]
    [InlineData("2.1", "2.1.0", -1)]
    [InlineData("02.14", "2.14", 0)]
    public void Compare(string a, string b, int expected) => Assert.Equal(expected, FirmwareRules.Compare(a, b));

    [Fact]
    public void Compare_sem_numero_e_null() => Assert.Null(FirmwareRules.Compare("beta", "1.0"));

    [Fact]
    public void Find_prefere_a_regra_mais_especifica_e_ignora_maiusculas()
    {
        var rules = new[] { new FirmwareBaselineRule("LiteBeam", "8.7.11"), new FirmwareBaselineRule("litebeam 5ac gen2", "8.7.15"),
                            new FirmwareBaselineRule(" ", "1") };
        Assert.Equal("8.7.15", FirmwareRules.Find(rules, "LiteBeam 5AC Gen2", null)!.Recommended);
        Assert.Equal("8.7.11", FirmwareRules.Find(rules, null, "Ubiquiti LiteBeam M5")!.Recommended);
        Assert.Null(FirmwareRules.Find(rules, "Cisco", "C2960X"));
    }

    [Fact]
    public void Evaluate()
    {
        var rule = new FirmwareBaselineRule("x", "6.49.10");
        Assert.Equal(FirmwareCheck.NoBaseline, FirmwareRules.Evaluate("6.49.10", null));
        Assert.Equal(FirmwareCheck.Unknown, FirmwareRules.Evaluate(null, rule));
        Assert.Equal(FirmwareCheck.UpToDate, FirmwareRules.Evaluate("6.49.10", rule));
        Assert.Equal(FirmwareCheck.Outdated, FirmwareRules.Evaluate("6.48.6", rule));
        Assert.Equal(FirmwareCheck.Newer, FirmwareRules.Evaluate("7.12", rule));
        Assert.Equal(FirmwareCheck.Outdated, FirmwareRules.Evaluate("beta", rule));
        // Mesma versão com número de build a mais = em dia; um número a mais depois de outra versão continua valendo.
        var uap = new FirmwareBaselineRule("UAP-AC-Pro", "6.6.77");
        Assert.Equal(FirmwareCheck.UpToDate, FirmwareRules.Evaluate("6.6.77.15382", uap));
        Assert.Equal(FirmwareCheck.Outdated, FirmwareRules.Evaluate("6.5.62.14788", uap));
        Assert.Equal(FirmwareCheck.Newer, FirmwareRules.Evaluate("6.6.78.1", uap));
    }
}

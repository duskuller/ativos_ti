using NetMap.Shared;
using Xunit;

namespace NetMap.Tests;

public class MaintenanceRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Ativa_inclui_inicio_e_exclui_fim()
    {
        Assert.True(MaintenanceRules.IsActive(Now, Now.AddHours(1), Now));
        Assert.False(MaintenanceRules.IsActive(Now.AddHours(-1), Now, Now));
        Assert.False(MaintenanceRules.IsActive(Now.AddMinutes(1), Now.AddHours(1), Now));
    }

    [Fact]
    public void Validacao()
    {
        Assert.Null(MaintenanceRules.Validate(Now, Now.AddHours(2), "Troca do switch", Now));
        Assert.NotNull(MaintenanceRules.Validate(Now, Now, "x", Now));
        Assert.NotNull(MaintenanceRules.Validate(Now.AddHours(-3), Now.AddHours(-1), "x", Now));
        Assert.NotNull(MaintenanceRules.Validate(Now, Now.AddDays(32), "x", Now));
        Assert.NotNull(MaintenanceRules.Validate(Now, Now.AddHours(1), "  ", Now));
        Assert.NotNull(MaintenanceRules.Validate(Now, Now.AddHours(1), new string('a', 201), Now));
    }

    [Theory]
    [InlineData(90, null)]
    [InlineData(61, null)]
    [InlineData(60, 60)]
    [InlineData(31, 60)]
    [InlineData(30, 30)]
    [InlineData(8, 30)]
    [InlineData(7, 7)]
    [InlineData(1, 7)]
    [InlineData(0, 0)]
    [InlineData(-10, 0)]
    public void Marco_do_vencimento(int daysLeft, int? stage) => Assert.Equal(stage, ExpiryRules.Stage(daysLeft));

    [Fact]
    public void Avisa_uma_vez_por_marco()
    {
        Assert.True(ExpiryRules.ShouldAlert(60, null));
        Assert.False(ExpiryRules.ShouldAlert(60, 60));
        Assert.True(ExpiryRules.ShouldAlert(30, 60));
        Assert.True(ExpiryRules.ShouldAlert(0, 60)); // pulou marcos: avisa só o atual
        Assert.False(ExpiryRules.ShouldAlert(null, null));
        Assert.False(ExpiryRules.ShouldAlert(30, 7));
    }

    [Fact]
    public void Dias_e_texto()
    {
        Assert.Equal(10, ExpiryRules.DaysLeft(new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 21)));
        Assert.Equal("vence em 10 dias", ExpiryRules.Describe(10));
        Assert.Equal("vence amanhã", ExpiryRules.Describe(1));
        Assert.Equal("vence hoje", ExpiryRules.Describe(0));
        Assert.Equal("vencida há 1 dia", ExpiryRules.Describe(-1));
        Assert.Equal("vencida há 5 dias", ExpiryRules.Describe(-5));
    }
}

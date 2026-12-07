using NetMap.Shared;
using Xunit;

public class VersionRulesTests
{
    [Theory]
    [InlineData("1.1.0", "1.1.2", true)]
    [InlineData("1.0.9", "1.1.0", true)]
    [InlineData("1.1.2", "1.1.2", false)]
    [InlineData("1.2.0", "1.1.2", false)]   // agente mais novo que o servidor: não avisa
    [InlineData("1.10.0", "1.9.9", false)]  // compara números, não texto
    [InlineData("1.1.1+abc", "1.1.2", true)]
    [InlineData(null, "1.1.2", false)]
    [InlineData("", "1.1.2", false)]
    [InlineData("dev", "1.1.2", false)]
    public void IsOutdated(string? agent, string server, bool expected) =>
        Assert.Equal(expected, VersionRules.IsOutdated(agent, server));
}

using NetMap.Server.Services;

namespace NetMap.Tests.Server;

public class PasswordRulesTests
{
    [Theory]
    [InlineData("curta1!", false)]            // menos de 10 caracteres
    [InlineData("aaaaaaaaaaaa", false)]       // repetitiva
    [InlineData("joao.silva2026", false)]     // contém o e-mail
    [InlineData("Minha1234567890", false)]    // sequência comum
    [InlineData("AtivosTI#2026", false)]      // nome do sistema
    [InlineData("Cajueiro-Verde-42", true)]
    [InlineData("tv da sala de ti 7", true)]
    public void Validates_new_passwords(string password, bool ok) =>
        Assert.Equal(ok, PasswordRules.Validate(password, "joao.silva@empresa.com.br") is null);

    [Fact]
    public void Stamp_claim_is_short_prefix() =>
        Assert.Equal(16, SessionValidation.StampOf(Guid.NewGuid().ToString("N")).Length);
}

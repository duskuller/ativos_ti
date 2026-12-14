using NetMap.Shared;
using Xunit;

namespace NetMap.Tests;

public class MachineHealthTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(100, 10, 90)]
    [InlineData(100, 100, 0)]
    [InlineData(100, 150, 0)]   // livre maior que o tamanho: não passa de 0%
    [InlineData(237.5, 20.1, 91.5)]
    public void UsedPercent_calcula(double size, double free, double expected) =>
        Assert.Equal(expected, MachineHealth.UsedPercent(new DiskInfo("C:", null, size, free)));

    [Fact]
    public void UsedPercent_sem_tamanho_e_null()
    {
        Assert.Null(MachineHealth.UsedPercent(new DiskInfo("C:", null, null, 10)));
        Assert.Null(MachineHealth.UsedPercent(new DiskInfo("C:", null, 0, 0)));
        Assert.Null(MachineHealth.UsedPercent(new DiskInfo("C:", null, 100, null)));
    }

    [Fact]
    public void Fullest_pega_o_mais_cheio()
    {
        var disks = new List<DiskInfo> { new("C:", null, 100, 50), new("D:", null, 500, 10), new("E:", null, null, null) };
        Assert.Equal("D:", MachineHealth.Fullest(disks)!.Drive);
        Assert.Null(MachineHealth.Fullest([new DiskInfo("X:")]));
        Assert.Null(MachineHealth.Fullest(null));
    }

    [Fact]
    public void NextAlerted_entra_com_90_e_so_sai_abaixo_de_85()
    {
        List<DiskInfo> At(double used) => [new DiskInfo("C:", null, 100, 100 - used)];
        Assert.Empty(MachineHealth.NextAlerted([], At(89.9)));
        Assert.Equal(["C:"], MachineHealth.NextAlerted([], At(90)));
        Assert.Equal(["C:"], MachineHealth.NextAlerted(["C:"], At(87)));   // oscilando: continua em alerta, sem novo aviso
        Assert.Empty(MachineHealth.NextAlerted(["C:"], At(84.9)));
        Assert.Empty(MachineHealth.NextAlerted(["c:"], []));                // disco sumiu
        Assert.Equal(["C:"], MachineHealth.NextAlerted(["c:"], [new DiskInfo("C:")])); // sem tamanho: mantém
    }

    [Fact]
    public void ProtectionIssues_lista_so_o_que_se_sabe_que_esta_errado()
    {
        Assert.Empty(MachineHealth.ProtectionIssues(null, Now));
        Assert.Empty(MachineHealth.ProtectionIssues(new SecurityInfo(), Now));
        Assert.Empty(MachineHealth.ProtectionIssues(new SecurityInfo("Microsoft Defender", true, true, null, Now.AddDays(-1), true,
            BitLockerOn: false), Now)); // BitLocker não entra

        Assert.Equal(["Antivírus desligado"], MachineHealth.ProtectionIssues(new SecurityInfo(AntivirusEnabled: false, RealTimeProtection: false), Now));
        Assert.Equal(["Proteção em tempo real desligada", "Antivírus desatualizado"],
            MachineHealth.ProtectionIssues(new SecurityInfo(AntivirusEnabled: true, RealTimeProtection: false, SignaturesUpdatedAt: Now.AddDays(-4)), Now));
        Assert.Equal(["Antivírus desatualizado"], MachineHealth.ProtectionIssues(new SecurityInfo(SignaturesUpToDate: false), Now));
        Assert.Equal(["Firewall desligado (Public)"],
            MachineHealth.ProtectionIssues(new SecurityInfo(FirewallEnabled: false, FirewallOffProfiles: ["Public"]), Now));
    }
}

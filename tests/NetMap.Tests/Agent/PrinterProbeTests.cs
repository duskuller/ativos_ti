using Lextm.SharpSnmpLib;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

public class PrinterProbeTests
{
    [Theory]
    [InlineData(500, 1000, 50)]
    [InlineData(1000, 1000, 100)]
    [InlineData(0, 1000, 0)]
    [InlineData(1, 3, 33)]
    [InlineData(1200, 1000, 100)]
    public void Computes_percent(int level, int max, int expected) =>
        Assert.Equal(expected, PrinterProbe.ComputePercent(level, max));

    [Theory]
    [InlineData(-3, 1000)] // "ainda há algum"
    [InlineData(-2, 1000)] // desconhecido
    [InlineData(50, -2)]
    [InlineData(50, 0)]
    public void Unknown_levels_are_null(int level, int max) =>
        Assert.Null(PrinterProbe.ComputePercent(level, max));

    [Fact]
    public void Severe_alert_makes_degraded_with_all_alerts()
    {
        var (deg, reason) = PrinterClassifier.Classify(new PrinterState(["Toner baixo", "Tampa aberta"], []));
        Assert.True(deg);
        Assert.Equal("Toner baixo, Tampa aberta", reason);
    }

    [Fact]
    public void Non_severe_alert_with_ok_supplies_stays_up()
    {
        var (deg, _) = PrinterClassifier.Classify(new PrinterState(["Toner baixo"], [new SupplyLevel("Toner", 15), new SupplyLevel("Cilindro", null)]));
        Assert.False(deg);
    }

    [Fact]
    public void Supply_below_ten_percent_makes_degraded()
    {
        var (deg, reason) = PrinterClassifier.Classify(new PrinterState(["Toner baixo"], [new SupplyLevel("Toner Preto", 4)]));
        Assert.True(deg);
        Assert.Equal("Toner baixo, Toner Preto 4%", reason);
    }

    [Theory]
    [InlineData("Sem papel", true)]
    [InlineData("Papel atolado", true)]
    [InlineData("Offline", true)]
    [InlineData("Bandeja de entrada vazia", true)]
    [InlineData("Toner baixo", false)]
    [InlineData("Papel acabando", false)]
    public void Severity(string alert, bool severe) => Assert.Equal(severe, PrinterClassifier.IsSevere(alert));

    [Fact]
    public void Every_shared_alert_label_is_known_to_classifier()
    {
        // Todos os bits ligados: garante que nenhum rótulo novo do Shared fique sem classificação consciente.
        var all = PrinterErrors.Decode([0xFF, 0xFF]);
        var nonSevere = all.Where(a => !PrinterClassifier.IsSevere(a)).ToList();
        Assert.Equal(5, nonSevere.Count);
    }

    [Fact]
    public async Task Probe_reads_alerts_and_supplies()
    {
        var snmp = new FakeSnmp();
        snmp.Values[PrinterProbe.OidErrorState] = new OctetString([0x40 | 0x20]); // sem papel + toner baixo
        snmp.Values[PrinterProbe.OidDeviceStatus] = new Integer32(3);
        snmp.Values[$"{PrinterProbe.OidSupplyDescr}.1.1"] = new OctetString("Black Toner");
        snmp.Values[$"{PrinterProbe.OidSupplyDescr}.1.2"] = new OctetString("Waste Toner");
        snmp.Values[$"{PrinterProbe.OidSupplyMax}.1.1"] = new Integer32(10000);
        snmp.Values[$"{PrinterProbe.OidSupplyMax}.1.2"] = new Integer32(100);
        snmp.Values[$"{PrinterProbe.OidSupplyLevel}.1.1"] = new Integer32(750);
        snmp.Values[$"{PrinterProbe.OidSupplyLevel}.1.2"] = new Integer32(-3);

        var probe = new PrinterProbe(snmp);
        var s = await probe.ProbeAsync(A.Device(cat: DeviceCategory.Printer, snmp: new SnmpSettings("public")), CancellationToken.None);

        Assert.Equal(["Sem papel", "Toner baixo"], s.Alerts);
        Assert.Equal([new SupplyLevel("Black Toner", 8), new SupplyLevel("Waste Toner", null)], s.Supplies);
    }

    [Fact]
    public async Task Probe_adds_failure_alert_when_hr_device_status_is_down()
    {
        var snmp = new FakeSnmp();
        snmp.Values[PrinterProbe.OidErrorState] = new OctetString([0x00]);
        snmp.Values[PrinterProbe.OidDeviceStatus] = new Integer32(5);
        var s = await new PrinterProbe(snmp).ProbeAsync(A.Device(snmp: new SnmpSettings("public")), CancellationToken.None);
        Assert.Equal([PrinterProbe.DeviceFailureAlert], s.Alerts);
        Assert.Empty(s.Supplies);
    }

    [Fact]
    public async Task Probe_throws_when_printer_does_not_answer()
    {
        var snmp = new FakeSnmp { Unreachable = true };
        await Assert.ThrowsAnyAsync<Exception>(() =>
            new PrinterProbe(snmp).ProbeAsync(A.Device(snmp: new SnmpSettings("public")), CancellationToken.None));
    }

    [Fact]
    public async Task Printer_with_other_hr_device_index_is_found()
    {
        // Ex.: Ricoh/Kyocera — a impressora não é o hrDeviceIndex 1.
        var snmp = new FakeSnmp();
        snmp.Values[$"{PrinterProbe.OidErrorStateColumn}.2"] = new OctetString([0x08]); // tampa aberta
        snmp.Values[$"{PrinterProbe.OidDeviceStatusColumn}.2"] = new Integer32(5);
        snmp.Values[$"{PrinterProbe.OidSupplyDescr}.2.1"] = new OctetString("Toner Preto");
        snmp.Values[$"{PrinterProbe.OidSupplyMax}.2.1"] = new Integer32(-2); // capacidade desconhecida
        snmp.Values[$"{PrinterProbe.OidSupplyLevel}.2.1"] = new Integer32(40);
        var s = await new PrinterProbe(snmp).ProbeAsync(A.Device(snmp: new SnmpSettings("public")), CancellationToken.None);
        Assert.Equal(["Tampa aberta", PrinterProbe.DeviceFailureAlert], s.Alerts);
        Assert.Equal([new SupplyLevel("Toner Preto", null)], s.Supplies);
    }

    [Theory]
    [InlineData(new byte[] { 0x40 }, "Sem papel")]            // 1 byte
    [InlineData(new byte[] { 0x00, 0x04 }, "Bandeja de entrada vazia")] // 2 bytes
    [InlineData(new byte[] { 0x04, 0x00, 0x00 }, "Papel atolado")] // bytes extras são ignorados
    public void Error_state_octet_string_lengths(byte[] raw, string expected) =>
        Assert.Equal([expected], PrinterErrors.Decode(PrinterProbe.ErrorStateBytes(new OctetString(raw))));

    [Fact]
    public void Error_state_as_integer_is_accepted()
    {
        Assert.Equal(["Sem papel"], PrinterErrors.Decode(PrinterProbe.ErrorStateBytes(new Integer32(0x40))));
        Assert.Equal(["Sem toner", "Bandeja de saída cheia"], PrinterErrors.Decode(PrinterProbe.ErrorStateBytes(new Integer32(0x1008))));
        Assert.Empty(PrinterProbe.ErrorStateBytes(null));
    }
}

using NetMap.Agent;
using NetMap.Agent.Checkers;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

public class DeviceTrackerTests
{
    private static readonly CheckResult Fail = CheckResult.Fail("Sem resposta ao ping");

    [Fact]
    public void Starts_unknown_and_produces_no_reading()
    {
        var t = new DeviceTracker(A.Device(), A.Config(), A.T0);
        Assert.Equal(DeviceStatus.Unknown, t.Status);
        Assert.Null(t.CreateReading());
        Assert.False(t.HasPendingChange);
    }

    [Fact]
    public void Goes_down_only_after_three_failures_with_ping_reason()
    {
        var t = new DeviceTracker(A.Device(), A.Config(), A.T0);
        t.Record(CheckResult.Ok(2), A.T0);
        Assert.Equal(DeviceStatus.Up, t.Status);

        Assert.False(t.Record(Fail, A.T0.AddSeconds(5)));
        Assert.False(t.Record(Fail, A.T0.AddSeconds(10)));
        Assert.Equal(DeviceStatus.Up, t.Status);
        Assert.True(t.Record(Fail, A.T0.AddSeconds(15)));

        Assert.Equal(DeviceStatus.Down, t.Status);
        Assert.Equal("Sem resposta ao ping", t.Reason);
        Assert.Equal(A.T0.AddSeconds(15), t.Since);
    }

    [Fact]
    public void Comes_back_up_after_two_successes()
    {
        var t = new DeviceTracker(A.Device(), A.Config(), A.T0);
        for (var i = 0; i < 3; i++) t.Record(Fail, A.T0);
        Assert.Equal(DeviceStatus.Down, t.Status);
        t.Record(CheckResult.Ok(1), A.T0.AddSeconds(5));
        Assert.Equal(DeviceStatus.Down, t.Status);
        t.Record(CheckResult.Ok(1), A.T0.AddSeconds(10));
        Assert.Equal(DeviceStatus.Up, t.Status);
        Assert.Null(t.Reason);
        Assert.Equal(A.T0.AddSeconds(10), t.Since);
    }

    [Fact]
    public void Gateway_with_high_loss_becomes_degraded_after_ten_samples()
    {
        var t = new DeviceTracker(A.Device(gateway: true), A.Config(), A.T0);
        // 3 falhas a cada 4 checagens nunca seguidas de 3: fica UP, mas com 25% de perda.
        var pattern = new[] { true, true, true, false };
        for (var i = 0; i < 9; i++)
            t.Record(pattern[i % 4] ? CheckResult.Ok(340) : Fail, A.T0);
        Assert.Equal(DeviceStatus.Up, t.Status); // só 9 amostras

        for (var i = 9; i < 20; i++)
            t.Record(pattern[i % 4] ? CheckResult.Ok(340) : Fail, A.T0);
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        Assert.Equal("Perda de 25% · latência 340 ms", t.Reason);
    }

    [Fact]
    public void Link_with_high_latency_becomes_degraded()
    {
        var t = new DeviceTracker(A.Device(cat: DeviceCategory.Link), A.Config(), A.T0);
        for (var i = 0; i < 10; i++) t.Record(CheckResult.Ok(340), A.T0);
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        Assert.Equal("Latência alta (340 ms)", t.Reason);
    }

    [Fact]
    public void Ordinary_device_with_high_latency_stays_up()
    {
        var t = new DeviceTracker(A.Device(cat: DeviceCategory.Camera), A.Config(), A.T0);
        for (var i = 0; i < 20; i++) t.Record(CheckResult.Ok(900), A.T0);
        Assert.Equal(DeviceStatus.Up, t.Status);
    }

    [Fact]
    public void Latency_changes_alone_do_not_create_a_pending_change()
    {
        var t = new DeviceTracker(A.Device(cat: DeviceCategory.Firewall), A.Config(), A.T0);
        for (var i = 0; i < 10; i++) t.Record(CheckResult.Ok(400), A.T0);
        var r = t.CreateReading()!.Value;
        t.MarkReported(r.Key);
        Assert.False(t.HasPendingChange);

        for (var i = 0; i < 11; i++) t.Record(CheckResult.Ok(900), A.T0.AddSeconds(5));
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        Assert.NotEqual(r.Reading.Reason, t.Reason); // texto mudou (nova mediana)...
        Assert.False(t.HasPendingChange);           // ...mas não é motivo para enviar já
        Assert.True(t.CreateReading()!.Value.Reading.LatencyMs > r.Reading.LatencyMs);
    }

    [Fact]
    public void Status_change_creates_pending_change_until_reported()
    {
        var t = new DeviceTracker(A.Device(), A.Config(), A.T0);
        t.Record(CheckResult.Ok(1), A.T0);
        Assert.True(t.HasPendingChange);
        var r = t.CreateReading()!.Value;
        Assert.Equal(DeviceStatus.Up, r.Reading.Status);
        t.MarkReported(r.Key);
        Assert.False(t.HasPendingChange);

        for (var i = 0; i < 3; i++) t.Record(Fail, A.T0);
        Assert.True(t.HasPendingChange);
        // Envio de uma chave antiga não confirma a mudança nova.
        t.MarkReported(r.Key);
        Assert.True(t.HasPendingChange);
    }

    [Fact]
    public void Printer_with_severe_alert_is_degraded_and_details_have_supplies()
    {
        var t = new DeviceTracker(A.Device(cat: DeviceCategory.Printer, snmp: new SnmpSettings("public")), A.Config(), A.T0);
        t.Record(CheckResult.Ok(1), A.T0);
        t.SetPrinterState(new PrinterState(["Sem papel", "Toner baixo"], [new SupplyLevel("Toner Preto", 40)]), A.T0);
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        Assert.Equal("Sem papel, Toner baixo", t.Reason);
        Assert.Equal(40, t.Details!.Supplies![0].Percent);
        Assert.Equal(["Sem papel", "Toner baixo"], t.Details.PrinterAlerts!);
    }

    [Fact]
    public void Printer_state_is_dropped_when_device_goes_down_and_port_diagnosis_shown()
    {
        var t = new DeviceTracker(A.Device(cat: DeviceCategory.Printer, snmp: new SnmpSettings("public")), A.Config(), A.T0);
        t.Record(CheckResult.Ok(1), A.T0);
        t.SetPrinterState(new PrinterState(["Sem papel"], []), A.T0);
        for (var i = 0; i < 3; i++) t.Record(Fail, A.T0);
        Assert.Equal(DeviceStatus.Down, t.Status);
        Assert.Null(t.Details);

        t.SetPortDiagnosis("Porta 12 do switch SW sem link", A.T0);
        Assert.Equal("Porta 12 do switch SW sem link", t.Details!.PortDiagnosis);
        Assert.True(t.HasPendingChange);

        t.Record(CheckResult.Ok(1), A.T0);
        t.Record(CheckResult.Ok(1), A.T0);
        Assert.Equal(DeviceStatus.Up, t.Status);
        Assert.Null(t.Details); // diagnóstico some e a impressora será lida de novo
        Assert.Null(t.LastPrinterPoll);
    }

    [Fact]
    public void Late_port_diagnosis_after_recovery_is_ignored()
    {
        var t = new DeviceTracker(A.Device(), A.Config(), A.T0);
        t.Record(CheckResult.Ok(1), A.T0);
        t.SetPortDiagnosis("x", A.T0);
        Assert.Null(t.Details);
    }

    [Fact]
    public void Changing_thresholds_keeps_current_state()
    {
        var d = A.Device();
        var t = new DeviceTracker(d, A.Config(d), A.T0);
        for (var i = 0; i < 3; i++) t.Record(Fail, A.T0);
        Assert.Equal(DeviceStatus.Down, t.Status);

        Assert.True(t.TryUpdate(d with { Name = "novo" }, A.Config(d) with { FailuresToDown = 5, SuccessesToUp = 3 }, A.T0.AddSeconds(30)));
        Assert.Equal(DeviceStatus.Down, t.Status);
        Assert.Equal(A.T0, t.Since);
        Assert.Equal("novo", t.Device.Name);
        t.Record(CheckResult.Ok(1), A.T0);
        t.Record(CheckResult.Ok(1), A.T0);
        Assert.Equal(DeviceStatus.Down, t.Status); // agora precisa de 3 sucessos
        t.Record(CheckResult.Ok(1), A.T0);
        Assert.Equal(DeviceStatus.Up, t.Status);
    }

    [Fact]
    public void Changing_ip_requires_new_tracker()
    {
        var d = A.Device();
        var t = new DeviceTracker(d, A.Config(d), A.T0);
        Assert.False(t.TryUpdate(d with { Ip = "10.0.0.99" }, A.Config(d), A.T0));
    }

    [Fact]
    public void Latency_uses_median_so_a_few_spikes_do_not_paint_the_link_yellow()
    {
        var t = new DeviceTracker(A.Device(gateway: true), A.Config(), A.T0);
        // 4G: maioria 80 ms, com picos de 1500 ms (média seria 425 ms ≥ 300).
        for (var i = 0; i < 20; i++) t.Record(CheckResult.Ok(i % 4 == 0 ? 1500 : 80), A.T0);
        Assert.Equal(DeviceStatus.Up, t.Status);
        Assert.Equal(80, t.CreateReading()!.Value.Reading.LatencyMs);
    }

    [Fact]
    public void Degraded_has_hysteresis_and_does_not_flap_around_the_threshold()
    {
        var t = new DeviceTracker(A.Device(cat: DeviceCategory.Link), A.Config(), A.T0);
        for (var i = 0; i < 20; i++) t.Record(i % 5 == 0 ? Fail : CheckResult.Ok(50), A.T0); // 20 % de perda
        Assert.Equal(DeviceStatus.Degraded, t.Status);

        // Perda cai para 15 % (abaixo do limite, mas acima de 50 % dele): continua amarelo.
        for (var i = 0; i < 20; i++) t.Record(i is 0 or 7 or 14 ? Fail : CheckResult.Ok(50), A.T0);
        Assert.Equal(DeviceStatus.Degraded, t.Status);

        // Perda cai para 5 %: volta ao verde.
        for (var i = 0; i < 20; i++) t.Record(i == 0 ? Fail : CheckResult.Ok(50), A.T0);
        Assert.Equal(DeviceStatus.Up, t.Status);
    }

    [Fact]
    public void Lost_probes_count_as_loss_but_not_as_failure()
    {
        var t = new DeviceTracker(A.Device(gateway: true), A.Config(), A.T0);
        for (var i = 0; i < 10; i++) t.Record(CheckResult.Ok(50, lostProbes: i % 2), A.T0);
        Assert.Equal(DeviceStatus.Degraded, t.Status); // 5 perdidos em 15 pings = 33 %
        Assert.StartsWith("Perda de 33%", t.Reason);
        Assert.Equal(33.3, t.CreateReading()!.Value.Reading.LossPercent);
    }

    [Fact]
    public void Tcp_port_closed_warning_makes_degraded_while_it_lasts()
    {
        var t = new DeviceTracker(A.Device(method: CheckMethod.Tcp, tcpPort: 5060), A.Config(), A.T0);
        t.Record(new CheckResult(true, null, null, 0, "Porta 5060 fechada (o equipamento responde, mas o serviço não)", true), A.T0);
        Assert.Equal(DeviceStatus.Degraded, t.Status);
        Assert.StartsWith("Porta 5060 fechada", t.Reason);
        t.Record(CheckResult.Ok(3, viaTcp: true), A.T0);
        Assert.Equal(DeviceStatus.Up, t.Status);
    }

    [Fact]
    public void Hint_tracks_down_state_and_which_method_answered()
    {
        var t = new DeviceTracker(A.Device(tcpPort: 9100), A.Config(), A.T0);
        Assert.Equal(default, t.Hint);
        t.Record(CheckResult.Ok(3, viaTcp: true), A.T0);
        Assert.True(t.Hint.PreferTcp);
        for (var i = 0; i < 3; i++) t.Record(Fail, A.T0);
        Assert.True(t.Hint.AlreadyDown);
        Assert.True(t.Hint.PreferTcp); // falha não muda a preferência
        t.Record(CheckResult.Ok(3), A.T0);
        Assert.False(t.Hint.PreferTcp);
    }

    [Fact]
    public void Down_reason_is_frozen_so_alternating_icmp_errors_do_not_cause_updates()
    {
        var t = new DeviceTracker(A.Device(), A.Config(), A.T0);
        for (var i = 0; i < 3; i++) t.Record(CheckResult.Fail("Destino inalcançável"), A.T0);
        var key = t.CreateReading()!.Value.Key;
        t.MarkReported(key);
        t.Record(Fail, A.T0);
        t.Record(CheckResult.Fail("Destino inalcançável"), A.T0);
        Assert.Equal("Destino inalcançável", t.Reason);
        Assert.False(t.HasPendingChange);
    }
}

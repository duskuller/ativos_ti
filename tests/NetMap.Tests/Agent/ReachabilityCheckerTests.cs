using System.Net;
using IPStatus = System.Net.NetworkInformation.IPStatus;
using NetMap.Agent;
using NetMap.Agent.Checkers;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

public class ReachabilityCheckerTests
{
    private readonly FakeIcmp _icmp = new();
    private readonly FakeTcp _tcp = new();
    private ReachabilityChecker Checker => new(_icmp, _tcp, A.Options());
    private static readonly CheckHint Normal = default;
    private static readonly CheckHint Down = new(AlreadyDown: true);

    [Fact]
    public async Task Auto_without_port_uses_ping_only()
    {
        var r = await Checker.CheckAsync(A.Device(), Normal, CancellationToken.None);
        Assert.False(r.Success);
        Assert.Equal("Sem resposta ao ping", r.FailureReason);
        Assert.Null(_tcp.LastPort);
    }

    [Fact]
    public async Task Auto_falls_back_to_tcp_when_ping_fails()
    {
        _tcp.Result = 3;
        var r = await Checker.CheckAsync(A.Device(tcpPort: 9100), Normal, CancellationToken.None);
        Assert.True(r.Success);
        Assert.Equal(3, r.LatencyMs);
        Assert.True(r.ViaTcp);
        Assert.Equal(9100, _tcp.LastPort);
    }

    [Fact]
    public async Task Auto_reason_mentions_ping_and_port()
    {
        var r = await Checker.CheckAsync(A.Device(tcpPort: 9100), Normal, CancellationToken.None);
        Assert.Equal("Sem resposta (ping e porta 9100)", r.FailureReason);
    }

    [Fact]
    public async Task Auto_does_not_try_tcp_when_ping_works()
    {
        _icmp.Result = 1;
        var r = await Checker.CheckAsync(A.Device(tcpPort: 9100), Normal, CancellationToken.None);
        Assert.True(r.Success);
        Assert.False(r.ViaTcp);
        Assert.Null(_tcp.LastPort);
    }

    [Fact]
    public async Task Auto_tries_tcp_first_when_ping_is_known_to_be_blocked()
    {
        _tcp.Result = 4;
        var r = await Checker.CheckAsync(A.Device(tcpPort: 9100), new CheckHint(PreferTcp: true), CancellationToken.None);
        Assert.True(r.Success);
        Assert.Equal(0, _icmp.Calls);
    }

    [Fact]
    public async Task Auto_with_tcp_first_falls_back_to_ping()
    {
        _icmp.Result = 7;
        var r = await Checker.CheckAsync(A.Device(tcpPort: 9100), new CheckHint(PreferTcp: true), CancellationToken.None);
        Assert.True(r.Success);
        Assert.False(r.ViaTcp);
        Assert.Equal(1, _tcp.Calls);
    }

    [Fact]
    public async Task Tcp_method_uses_category_default_port_and_skips_ping()
    {
        var r = await Checker.CheckAsync(A.Device(cat: DeviceCategory.Printer, method: CheckMethod.Tcp), Normal, CancellationToken.None);
        Assert.False(r.Success);
        Assert.Equal("Sem resposta na porta 9100", r.FailureReason);
        Assert.Equal(0, _icmp.Calls);
        Assert.Equal(2, _tcp.Calls); // segunda tentativa
    }

    // ---- segunda tentativa de ping (falso positivo por pacote perdido) ----

    [Fact]
    public async Task One_lost_ping_is_retried_and_counted_as_loss_not_failure()
    {
        _icmp.Sequence.Enqueue(PingReply.Timeout);
        _icmp.Sequence.Enqueue(new PingReply(42));
        var r = await Checker.CheckAsync(A.Device(method: CheckMethod.Icmp), Normal, CancellationToken.None);
        Assert.True(r.Success);
        Assert.Equal(42, r.LatencyMs);
        Assert.Equal(1, r.LostProbes);
        Assert.Equal(2, _icmp.Calls);
    }

    [Fact]
    public async Task Both_pings_lost_is_a_failure_with_two_lost_probes()
    {
        var r = await Checker.CheckAsync(A.Device(method: CheckMethod.Icmp), Normal, CancellationToken.None);
        Assert.False(r.Success);
        Assert.Equal(2, r.LostProbes);
        Assert.Equal(2, _icmp.Calls);
    }

    [Fact]
    public async Task Device_already_down_gets_a_single_ping()
    {
        var r = await Checker.CheckAsync(A.Device(method: CheckMethod.Icmp), Down, CancellationToken.None);
        Assert.False(r.Success);
        Assert.Equal(1, _icmp.Calls);
    }

    [Fact]
    public async Task Slow_first_ping_triggers_second_and_late_first_answer_still_counts()
    {
        var slow = new SlowIcmp();
        var opts = Microsoft.Extensions.Options.Options.Create(new AgentOptions { PingRetryAfterMs = 20 });
        var task = new ReachabilityChecker(slow, _tcp, opts).CheckAsync(A.Device(method: CheckMethod.Icmp), Normal, CancellationToken.None);
        await slow.SecondSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        slow.First.SetResult(new PingReply(900)); // satélite: o primeiro chega atrasado
        var r = await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(r.Success);
        Assert.Equal(900, r.LatencyMs);
        Assert.Equal(0, r.LostProbes);
    }

    [Fact]
    public async Task Specific_icmp_error_becomes_the_reason()
    {
        _icmp.Failure = IcmpChecker.Describe(IPStatus.DestinationNetworkUnreachable);
        var r = await Checker.CheckAsync(A.Device(), Normal, CancellationToken.None);
        Assert.Equal("Sem rota até a rede do equipamento (VPN ou rota fora?)", r.FailureReason);
    }

    // ---- porta recusada (RST) prova que o equipamento está ligado ----

    [Fact]
    public async Task Auto_refused_port_means_device_is_up()
    {
        _tcp.Outcome = TcpOutcome.Refused;
        var r = await Checker.CheckAsync(A.Device(tcpPort: 9100), Normal, CancellationToken.None);
        Assert.True(r.Success);
        Assert.Null(r.LatencyMs); // tempo de um "recusado" não é latência
        Assert.Null(r.Warning);
    }

    [Fact]
    public async Task Tcp_method_refused_port_is_up_with_warning()
    {
        _tcp.Outcome = TcpOutcome.Refused;
        var r = await Checker.CheckAsync(A.Device(method: CheckMethod.Tcp, tcpPort: 5060), Normal, CancellationToken.None);
        Assert.True(r.Success);
        Assert.Equal("Porta 5060 fechada (o equipamento responde, mas o serviço não)", r.Warning);
    }

    [Fact]
    public async Task Refused_can_be_configured_as_failure()
    {
        _tcp.Outcome = TcpOutcome.Refused;
        var opts = Microsoft.Extensions.Options.Options.Create(new AgentOptions { TcpRefusedMeansUp = false });
        var r = await new ReachabilityChecker(_icmp, _tcp, opts)
            .CheckAsync(A.Device(method: CheckMethod.Tcp, tcpPort: 22), Normal, CancellationToken.None);
        Assert.False(r.Success);
        Assert.Equal("Porta 22 recusou a conexão", r.FailureReason);
    }

    private sealed class SlowIcmp : IIcmpChecker
    {
        public TaskCompletionSource<PingReply> First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondSent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;
        public Task<PingReply> PingAsync(string host, int timeoutMs, CancellationToken ct)
        {
            if (Interlocked.Increment(ref _calls) == 1) return First.Task;
            SecondSent.TrySetResult();
            return Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => PingReply.Timeout, TaskScheduler.Default);
        }
    }
}

public class HostResolverTests
{
    [Fact]
    public async Task Ip_is_returned_without_dns()
    {
        var r = new HostResolver(TimeProvider.System) { Lookup = (_, _) => throw new Exception("não deveria consultar") };
        Assert.Equal(IPAddress.Parse("10.1.2.3"), await r.ResolveAsync(" 10.1.2.3 ", CancellationToken.None));
    }

    [Fact]
    public async Task Names_are_cached_prefer_ipv4_and_survive_dns_outage()
    {
        var time = new ManualTime(A.T0);
        var calls = 0;
        var dnsDown = false;
        var r = new HostResolver(time)
        {
            Lookup = (_, _) =>
            {
                calls++;
                if (dnsDown) throw new System.Net.Sockets.SocketException(11001);
                return Task.FromResult(new[] { IPAddress.Parse("fe80::1"), IPAddress.Parse("10.0.0.5") });
            },
        };
        Assert.Equal(IPAddress.Parse("10.0.0.5"), await r.ResolveAsync("impressora01", CancellationToken.None));
        await r.ResolveAsync("impressora01", CancellationToken.None);
        Assert.Equal(1, calls);

        time.Advance(TimeSpan.FromMinutes(2));
        dnsDown = true;
        Assert.Equal(IPAddress.Parse("10.0.0.5"), await r.ResolveAsync("impressora01", CancellationToken.None)); // usa a última boa

        time.Advance(TimeSpan.FromMinutes(15));
        var ex = await Assert.ThrowsAsync<HostNotFoundException>(() => r.ResolveAsync("impressora01", CancellationToken.None).AsTask());
        Assert.Equal("Nome impressora01 não encontrado no DNS", ex.Message);
    }
}

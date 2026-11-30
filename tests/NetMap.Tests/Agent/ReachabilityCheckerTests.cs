using NetMap.Agent.Checkers;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

public class ReachabilityCheckerTests
{
    private readonly FakeIcmp _icmp = new();
    private readonly FakeTcp _tcp = new();
    private ReachabilityChecker Checker => new(_icmp, _tcp, A.Options());

    [Fact]
    public async Task Auto_without_port_uses_ping_only()
    {
        var r = await Checker.CheckAsync(A.Device(), CancellationToken.None);
        Assert.False(r.Success);
        Assert.Equal("Sem resposta ao ping", r.FailureReason);
        Assert.Null(_tcp.LastPort);
    }

    [Fact]
    public async Task Auto_falls_back_to_tcp_when_ping_fails()
    {
        _tcp.Result = 3;
        var r = await Checker.CheckAsync(A.Device(tcpPort: 9100), CancellationToken.None);
        Assert.True(r.Success);
        Assert.Equal(3, r.LatencyMs);
        Assert.Equal(9100, _tcp.LastPort);
    }

    [Fact]
    public async Task Auto_reason_mentions_ping_and_port()
    {
        var r = await Checker.CheckAsync(A.Device(tcpPort: 9100), CancellationToken.None);
        Assert.Equal("Sem resposta (ping e porta 9100)", r.FailureReason);
    }

    [Fact]
    public async Task Auto_does_not_try_tcp_when_ping_works()
    {
        _icmp.Result = 1;
        var r = await Checker.CheckAsync(A.Device(tcpPort: 9100), CancellationToken.None);
        Assert.True(r.Success);
        Assert.Null(_tcp.LastPort);
    }

    [Fact]
    public async Task Tcp_method_uses_category_default_port_and_skips_ping()
    {
        var r = await Checker.CheckAsync(A.Device(cat: DeviceCategory.Printer, method: CheckMethod.Tcp), CancellationToken.None);
        Assert.False(r.Success);
        Assert.Equal("Sem resposta na porta 9100", r.FailureReason);
        Assert.Equal(0, _icmp.Calls);
    }
}

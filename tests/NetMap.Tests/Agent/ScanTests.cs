using System.Collections.Concurrent;
using System.Net;
using Lextm.SharpSnmpLib;
using Microsoft.Extensions.Logging.Abstractions;
using NetMap.Agent;
using NetMap.Agent.Checkers;
using NetMap.Agent.Scan;
using NetMap.Agent.Server;
using NetMap.Shared;

namespace NetMap.Tests.Agent;

/// <summary>Servidor falso: guarda os relatórios de varredura recebidos.</summary>
internal sealed class FakeScanServer : IServerClient
{
    public ConcurrentQueue<(Guid Id, ScanReport Report)> Reports { get; } = new();
    public int FailNext { get; set; }

    public Task<AgentConfig> GetConfigAsync(CancellationToken ct) => throw new NotSupportedException();
    public Task SendReportAsync(AgentReport report, CancellationToken ct) => Task.CompletedTask;

    public Task SendScanReportAsync(Guid scanId, ScanReport report, CancellationToken ct)
    {
        if (FailNext > 0) { FailNext--; throw new HttpRequestException("servidor fora"); }
        Reports.Enqueue((scanId, report));
        return Task.CompletedTask;
    }

    public List<ScanReport> For(Guid id) => Reports.Where(r => r.Id == id).Select(r => r.Report).ToList();
}

/// <summary>Testador falso: resposta por IP; <see cref="Gate"/> segura um IP para forçar envios parciais.</summary>
internal sealed class FakeProber : IHostProber
{
    public Func<IPAddress, DiscoveredHost?> Answer { get; set; } = _ => null;
    public ConcurrentDictionary<string, int> Calls { get; } = new();
    public string? HoldIp { get; set; }
    public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<DiscoveredHost?> ProbeAsync(IPAddress ip, IReadOnlyList<int> ports, SnmpSettings snmp, CancellationToken ct)
    {
        Calls.AddOrUpdate(ip.ToString(), 1, (_, n) => n + 1);
        if (ip.ToString() == HoldIp) await Gate.Task.WaitAsync(ct);
        return Answer(ip);
    }
}

/// <summary>TCP falso com resposta por porta (as demais: sem resposta).</summary>
internal sealed class PortTcp : ITcpChecker
{
    public Dictionary<int, TcpOutcome> ByPort { get; } = new();
    public Task<TcpReply> ConnectAsync(string host, int port, int timeoutMs, CancellationToken ct) =>
        Task.FromResult(ByPort.TryGetValue(port, out var o)
            ? new TcpReply(o, o == TcpOutcome.Open ? 3 : 1)
            : new TcpReply(TcpOutcome.NoAnswer));
}

public class ScanManagerTests
{
    private readonly FakeScanServer _server = new();
    private readonly FakeProber _prober = new();

    private ScanManager Manager() =>
        new(_prober, _server, TimeProvider.System, NullLogger<ScanManager>.Instance) { ReportEvery = TimeSpan.FromMilliseconds(20) };

    private static ScanRequest Scan(string target, Guid? id = null) => new(id ?? Guid.NewGuid(), target, [80, 9100], null);

    private static DiscoveredHost Host(IPAddress ip) => new(ip.ToString(), null, 1, [80], null, null, DeviceCategory.Other);

    [Fact]
    public async Task Runs_each_scan_id_only_once_even_if_listed_repeatedly()
    {
        var m = Manager();
        var scan = Scan("10.2.1.0/30"); // 2 hosts
        _prober.Answer = Host;
        m.Apply([scan], CancellationToken.None);
        m.Apply([scan], CancellationToken.None);
        await m.WaitForAllAsync();
        m.Apply([scan], CancellationToken.None);
        await m.WaitForAllAsync();

        Assert.Equal(2, _prober.Calls.Count);
        Assert.All(_prober.Calls.Values, n => Assert.Equal(1, n));
        Assert.Single(_server.For(scan.Id), r => r.Completed);
    }

    [Fact]
    public async Task Sends_partial_reports_then_final()
    {
        var m = Manager();
        var scan = Scan("10.2.1.0/29"); // .1 a .6
        _prober.Answer = ip => ip.ToString() is "10.2.1.2" or "10.2.1.5" ? Host(ip) : null;
        _prober.HoldIp = "10.2.1.5";
        m.Apply([scan], CancellationToken.None);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!_server.For(scan.Id).Any(r => !r.Completed && r.Scanned == 5) && DateTime.UtcNow < deadline) await Task.Delay(10);
        _prober.Gate.SetResult();
        await m.WaitForAllAsync();

        var reports = _server.For(scan.Id);
        Assert.False(reports.First().Completed);
        var partial = reports.Last(r => !r.Completed);
        Assert.Equal(6, partial.Total);
        Assert.Equal(5, partial.Scanned);
        Assert.Equal(["10.2.1.2"], partial.Hosts.Select(h => h.Ip));

        var final = reports.Last();
        Assert.True(final.Completed);
        Assert.Null(final.Error);
        Assert.Equal(6, final.Scanned);
        Assert.Equal(["10.2.1.2", "10.2.1.5"], final.Hosts.Select(h => h.Ip));
        Assert.Single(reports, r => r.Completed);
    }

    [Fact]
    public async Task Invalid_target_sends_final_report_with_error()
    {
        var m = Manager();
        var scan = Scan("10.2.1.0/16");
        m.Apply([scan], CancellationToken.None);
        await m.WaitForAllAsync();

        var r = Assert.Single(_server.For(scan.Id));
        Assert.True(r.Completed);
        Assert.False(string.IsNullOrEmpty(r.Error));
        Assert.Equal(0, r.Total);
        Assert.Empty(r.Hosts);
        Assert.Empty(_prober.Calls);
    }

    [Fact]
    public async Task Scan_removed_from_config_is_cancelled_without_final_report()
    {
        var m = Manager();
        var scan = Scan("10.2.1.7");
        _prober.HoldIp = "10.2.1.7";
        m.Apply([scan], CancellationToken.None);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (_prober.Calls.IsEmpty && DateTime.UtcNow < deadline) await Task.Delay(10);

        m.Apply(null, CancellationToken.None);
        await m.WaitForAllAsync();
        Assert.DoesNotContain(_server.For(scan.Id), r => r.Completed);
    }

    [Fact]
    public async Task Final_report_is_resent_when_scan_is_listed_again()
    {
        var m = Manager();
        var scan = Scan("10.2.1.9");
        _server.FailNext = 1;
        m.Apply([scan], CancellationToken.None);
        await m.WaitForAllAsync();
        Assert.Empty(_server.For(scan.Id));

        m.Apply([scan], CancellationToken.None);
        await m.WaitForAllAsync();
        Assert.Single(_server.For(scan.Id), r => r.Completed);
        Assert.Single(_prober.Calls); // não varreu de novo
    }

    [Fact]
    public void Ports_are_sanitized()
    {
        Assert.Equal(Discovery.DefaultPorts, ScanManager.SanitizePorts(null));
        Assert.Equal([80, 443], ScanManager.SanitizePorts([80, 0, 443, 80, 70000]));
        Assert.Empty(ScanManager.SanitizePorts([]));
    }
}

public class HostProberTests
{
    private readonly FakeIcmp _icmp = new();
    private readonly PortTcp _tcp = new();
    private readonly FakeSnmp _snmp = new() { Unreachable = true };
    private string? _ptr;

    private HostProber Prober(bool refusedMeansUp = true) =>
        new(_icmp, _tcp, _snmp, Microsoft.Extensions.Options.Options.Create(new AgentOptions { TcpRefusedMeansUp = refusedMeansUp }),
            (_, _) => Task.FromResult(_ptr));

    private static readonly IPAddress Ip = IPAddress.Parse("10.2.1.20");
    private static readonly SnmpSettings Public = new("public");

    [Fact]
    public async Task Host_answering_only_on_a_port_is_found_and_suggested_as_printer()
    {
        _tcp.ByPort[9100] = TcpOutcome.Open;
        var h = await Prober().ProbeAsync(Ip, Discovery.DefaultPorts, Public, CancellationToken.None);
        Assert.NotNull(h);
        Assert.Equal("10.2.1.20", h.Ip);
        Assert.Equal([9100], h.OpenPorts);
        Assert.Equal(3, h.LatencyMs); // sem ping: tempo da conexão TCP
        Assert.Equal(DeviceCategory.Printer, h.SuggestedCategory);
        Assert.False(h.Pinged); // informa ao servidor que só a porta respondeu (filtro de IPs "fantasmas")
    }

    [Fact]
    public async Task Refused_port_proves_host_exists_but_is_not_listed_as_open()
    {
        _tcp.ByPort[80] = TcpOutcome.Refused;
        var h = await Prober().ProbeAsync(Ip, [80, 443], Public, CancellationToken.None);
        Assert.NotNull(h);
        Assert.Empty(h.OpenPorts);

        Assert.Null(await Prober(refusedMeansUp: false).ProbeAsync(Ip, [80, 443], Public, CancellationToken.None));
    }

    [Fact]
    public async Task Silent_ip_is_not_found()
    {
        Assert.Null(await Prober().ProbeAsync(Ip, Discovery.DefaultPorts, Public, CancellationToken.None));
    }

    [Fact]
    public async Task Ping_reply_snmp_and_dns_feed_the_suggestion()
    {
        _icmp.Result = 7;
        _snmp.Unreachable = false;
        _snmp.Values["1.3.6.1.2.1.1.5.0"] = new OctetString("SW-ANDAR2");
        _snmp.Values["1.3.6.1.2.1.1.1.0"] = new OctetString("Cisco IOS Software, Catalyst L3 Switch");
        _ptr = "sw-andar2.empresa.local.";
        var h = await Prober().ProbeAsync(Ip, [22, 80], Public, CancellationToken.None);
        Assert.NotNull(h);
        Assert.Equal(7, h.LatencyMs);
        Assert.True(h.Pinged);
        Assert.Equal("SW-ANDAR2", h.SnmpSysName);
        Assert.Equal("sw-andar2.empresa.local", h.Hostname);
        Assert.Equal(Discovery.Suggest(h.OpenPorts, h.SnmpSysDescr, h.Hostname), h.SuggestedCategory);
        Assert.Equal(DeviceCategory.Switch, h.SuggestedCategory);
    }

    [Fact]
    public async Task Dns_returning_the_ip_itself_means_no_hostname()
    {
        _icmp.Result = 1;
        _ptr = "10.2.1.20";
        var h = await Prober().ProbeAsync(Ip, [], Public, CancellationToken.None);
        Assert.NotNull(h);
        Assert.Null(h.Hostname);
        Assert.Null(h.SnmpSysName);
        Assert.Equal(DeviceCategory.Other, h.SuggestedCategory);
    }
}

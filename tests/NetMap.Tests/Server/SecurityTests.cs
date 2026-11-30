using System.Net;
using NetMap.Server.Endpoints;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

public class SecurityTests
{
    [Theory]
    [InlineData("169.254.169.254", true, true)]   // metadados da nuvem: sempre bloqueado
    [InlineData("::ffff:169.254.169.254", true, true)]
    [InlineData("fd00:ec2::254", true, true)]
    [InlineData("0.0.0.0", true, true)]
    [InlineData("10.0.0.5", true, false)]         // fase 1 (empresa): rede interna liberada
    [InlineData("127.0.0.1", true, false)]
    [InlineData("10.0.0.5", false, true)]         // SaaS: rede interna bloqueada
    [InlineData("172.16.1.1", false, true)]
    [InlineData("172.32.0.1", false, false)]
    [InlineData("192.168.0.1", false, true)]
    [InlineData("127.0.0.1", false, true)]
    [InlineData("100.64.0.1", false, true)]
    [InlineData("169.254.10.10", false, true)]
    [InlineData("224.0.0.1", false, true)]
    [InlineData("::1", false, true)]
    [InlineData("fe80::1", false, true)]
    [InlineData("fc00::1", false, true)]
    [InlineData("::ffff:10.1.2.3", false, true)]
    [InlineData("64:ff9b::a00:1", false, true)]   // NAT64 de 10.0.0.1
    [InlineData("2002:0a00:0001::1", false, true)] // 6to4 de 10.0.0.1
    [InlineData("8.8.8.8", false, false)]
    [InlineData("2606:4700:4700::1111", false, false)]
    public void Outbound_guard_classifies_addresses(string ip, bool allowPrivate, bool blocked) =>
        Assert.Equal(blocked, OutboundGuard.IsBlocked(IPAddress.Parse(ip), allowPrivate));

    [Fact]
    public async Task Outbound_handler_refuses_private_destination_when_not_allowed()
    {
        using var client = new HttpClient(OutboundGuard.CreateHandler(() => false));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("http://127.0.0.1:9/"));
        Assert.Contains("não permitido", ex.Message);
        ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("http://169.254.169.254/latest/meta-data/"));
        Assert.Contains("não permitido", ex.Message);
    }

    private const string Hosts = "logic.azure.com,logic.azure.us,powerplatform.com";

    [Theory]
    [InlineData("https://prod-12.westus.logic.azure.com:443/workflows/abc/triggers/manual/paths/invoke?sig=x", true)]
    [InlineData("https://default1234.56.environment.api.powerplatform.com:443/powerautomate/automations/direct/workflows/x", true)]
    [InlineData("http://prod-12.westus.logic.azure.com/workflows/abc", false)] // sem https
    [InlineData("https://logic.azure.com.evil.example/x", false)]
    [InlineData("https://evillogic.azure.com/x", false)]
    [InlineData("https://169.254.169.254/latest", false)]
    [InlineData("https://user:pw@prod.logic.azure.com/x", false)]
    [InlineData("nada", false)]
    public void Teams_url_must_be_https_and_microsoft(string url, bool ok) =>
        Assert.Equal(ok, OutboundGuard.ValidateTeamsUrl(url, Hosts) is null);

    [Fact]
    public void Teams_url_allowlist_can_be_disabled() =>
        Assert.Null(OutboundGuard.ValidateTeamsUrl("https://relay.empresa.local/teams", ""));

    [Theory]
    [InlineData("same-origin", null, true)]
    [InlineData("none", null, true)]
    [InlineData("same-site", "https://outro.netmap.com.br", false)]
    [InlineData("cross-site", "https://evil.example", false)]
    [InlineData(null, "https://netmap.empresa.com.br", true)]
    [InlineData(null, "https://evil.example", false)]
    [InlineData(null, "null", false)]
    [InlineData(null, null, true)] // cliente não-navegador (curl, scripts)
    public void Same_origin_check(string? secFetchSite, string? origin, bool allowed) =>
        Assert.Equal(allowed, SameOriginGuard.IsSameOrigin(secFetchSite, origin, "https", "netmap.empresa.com.br"));

    [Fact]
    public void Agent_report_texts_are_truncated()
    {
        var r = new DeviceReading(Guid.NewGuid(), DeviceStatus.Down, new string('x', 5000), null, null, DateTimeOffset.UtcNow,
            new DeviceDetails(Enumerable.Repeat(new string('a', 1000), 100).ToList(),
                Enumerable.Repeat(new SupplyLevel(new string('s', 1000), 5), 100).ToList(), new string('p', 5000)));
        var s = AgentEndpoints.Sanitize(r);
        Assert.Equal(500, s.Reason!.Length);
        Assert.Equal(20, s.Details!.PrinterAlerts!.Count);
        Assert.All(s.Details.PrinterAlerts, a => Assert.Equal(200, a.Length));
        Assert.Equal(32, s.Details.Supplies!.Count);
        Assert.Equal(500, s.Details.PortDiagnosis!.Length);
    }

    [Fact]
    public void Tv_tokens_are_long_and_random()
    {
        var a = Keys.NewTvToken();
        Assert.Equal(48, a.Length);
        Assert.NotEqual(a, Keys.NewTvToken());
        Assert.NotEqual(SessionValidation.TvFingerprint(a), SessionValidation.TvFingerprint(Keys.NewTvToken()));
        Assert.DoesNotContain(a, SessionValidation.TvFingerprint(a));
    }
}

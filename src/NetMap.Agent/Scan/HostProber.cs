using System.Net;
using Microsoft.Extensions.Options;
using NetMap.Agent.Checkers;
using NetMap.Agent.Snmp;
using NetMap.Shared;

namespace NetMap.Agent.Scan;

/// <summary>Testa um único IP da varredura. Null = nada respondeu (endereço livre ou equipamento desligado).</summary>
public interface IHostProber
{
    Task<DiscoveredHost?> ProbeAsync(IPAddress ip, IReadOnlyList<int> ports, SnmpSettings snmp, CancellationToken ct);
}

/// <summary>
/// Teste rápido de um IP na varredura de rede:
/// <list type="bullet">
/// <item>Ping (1 tentativa) e as portas TCP pedidas, tudo ao mesmo tempo. Muitas impressoras/telefones bloqueiam
/// ping, por isso as portas são testadas em TODO IP, não só em quem respondeu ao ping.</item>
/// <item>"Encontrado" = respondeu ao ping, OU alguma porta conectou, OU alguma porta foi recusada (RST prova que o
/// equipamento existe; vale só se <see cref="AgentOptions.TcpRefusedMeansUp"/>). Porta recusada não entra na lista de abertas.</item>
/// <item>Só para quem foi encontrado: DNS reverso e SNMP (sysName/sysDescr), com tempo curto e sem repetição;
/// falhas são ignoradas.</item>
/// </list>
/// </summary>
public sealed class HostProber(
    IIcmpChecker icmp,
    ITcpChecker tcp,
    ISnmpClient snmp,
    IOptions<AgentOptions> options,
    Func<IPAddress, CancellationToken, Task<string?>> reverseDns) : IHostProber
{
    public const int PingTimeoutMs = 1000;
    public const int ConnectTimeoutMs = 800;
    public const int DnsTimeoutMs = 1000;
    public const int SnmpTimeoutMs = 1000;
    public const int MaxTextLength = 300;

    private const string SysDescrOid = "1.3.6.1.2.1.1.1.0";
    private const string SysNameOid = "1.3.6.1.2.1.1.5.0";

    private readonly bool _refusedMeansUp = options.Value.TcpRefusedMeansUp;

    /// <summary>Monta o testador real. O SNMP da varredura usa um cliente próprio: tempo curto e sem repetição
    /// (as opções do monitoramento, com repetição, deixariam a varredura lenta em IPs sem SNMP).</summary>
    public static HostProber Create(IServiceProvider sp)
    {
        var options = sp.GetRequiredService<IOptions<AgentOptions>>();
        var resolver = sp.GetRequiredService<IHostResolver>();
        var o = options.Value;
        var scanSnmpOptions = Options.Create(new AgentOptions
        {
            SnmpTimeoutMs = SnmpTimeoutMs,
            SnmpRetries = 0,
            SnmpMaxRepetitions = o.SnmpMaxRepetitions,
        });
        return new HostProber(
            sp.GetRequiredService<IIcmpChecker>(),
            sp.GetRequiredService<ITcpChecker>(),
            new SnmpClient(scanSnmpOptions, resolver),
            options,
            ReverseDnsAsync);
    }

    public async Task<DiscoveredHost?> ProbeAsync(IPAddress ip, IReadOnlyList<int> ports, SnmpSettings snmpSettings, CancellationToken ct)
    {
        var host = ip.ToString();
        var pingTask = PingAsync(host, ct);
        var portTasks = ports.Select(p => ConnectAsync(host, p, ct)).ToArray();
        var ping = await pingTask;
        var replies = await Task.WhenAll(portTasks);

        var open = replies.Where(r => r.Reply.Outcome == TcpOutcome.Open).ToList();
        var refused = replies.Any(r => r.Reply.Outcome == TcpOutcome.Refused);
        if (!ping.Ok && open.Count == 0 && !(refused && _refusedMeansUp)) return null;

        var openPorts = open.Select(r => r.Port).Distinct().Order().ToList();
        var latency = ping.Ms ?? open.Select(r => r.Reply.Ms).Where(ms => ms is not null).Min();

        // DNS reverso e SNMP ao mesmo tempo (cada um tem tempo máximo próprio).
        var dnsTask = HostnameAsync(ip, ct);
        var (sysName, sysDescr) = await ReadSnmpAsync(host, snmpSettings, ct);
        var hostname = await dnsTask;

        return new DiscoveredHost(host, hostname, latency, openPorts, sysName, sysDescr,
            Discovery.Suggest(openPorts, sysDescr, hostname ?? sysName), ping.Ok);
    }

    private async Task<PingReply> PingAsync(string host, CancellationToken ct)
    {
        try { return await icmp.PingAsync(host, PingTimeoutMs, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return PingReply.Timeout; }
    }

    private async Task<(int Port, TcpReply Reply)> ConnectAsync(string host, int port, CancellationToken ct)
    {
        try { return (port, await tcp.ConnectAsync(host, port, ConnectTimeoutMs, ct)); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return (port, new TcpReply(TcpOutcome.NoAnswer)); }
    }

    private async Task<string?> HostnameAsync(IPAddress ip, CancellationToken ct)
    {
        try
        {
            var name = (await reverseDns(ip, ct).WaitAsync(TimeSpan.FromMilliseconds(DnsTimeoutMs), ct))?.Trim().TrimEnd('.');
            return string.IsNullOrEmpty(name) || IPAddress.TryParse(name, out _) ? null : Clip(name);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return null; }
    }

    /// <summary>sysName primeiro; se não respondeu, nem tenta o sysDescr (evita esperar duas vezes).</summary>
    private async Task<(string? SysName, string? SysDescr)> ReadSnmpAsync(string host, SnmpSettings settings, CancellationToken ct)
    {
        var target = new SnmpTarget(host, settings);
        string? sysName;
        try { sysName = Clip(SnmpData.ToText(await snmp.GetAsync(target, SysNameOid, ct))); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return (null, null); }

        try { return (sysName, Clip(SnmpData.ToText(await snmp.GetAsync(target, SysDescrOid, ct)))); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return (sysName, null); }
    }

    private static string? Clip(string? s)
    {
        if (s is null) return null;
        s = s.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (s.Length == 0) return null;
        return s.Length <= MaxTextLength ? s : s[..MaxTextLength];
    }

    /// <summary>DNS reverso (PTR) do sistema. O tempo máximo é aplicado por quem chama.</summary>
    public static async Task<string?> ReverseDnsAsync(IPAddress ip, CancellationToken ct)
    {
        var entry = await Dns.GetHostEntryAsync(ip.ToString(), ct);
        return entry.HostName;
    }
}

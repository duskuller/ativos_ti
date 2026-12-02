using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using NetMap.Agent.Server;
using NetMap.Shared;

namespace NetMap.Agent.Scan;

/// <summary>
/// Varreduras de rede pedidas na tela (vêm em <see cref="AgentConfig.Scans"/>).
/// <list type="bullet">
/// <item>O servidor continua listando a varredura enquanto ela está pendente/rodando: cada Id roda UMA vez
/// (os Ids já vistos ficam em memória e repetições são ignoradas).</item>
/// <item>Roda em segundo plano, com limite próprio de IPs simultâneos (<see cref="ParallelHosts"/>), separado do
/// limite das checagens do monitoramento: a varredura nunca atrasa o ciclo de 5 s.</item>
/// <item>Envia parcial a cada <see cref="ReportEvery"/> (tudo o que achou até agora) e o resultado final.
/// Faixa inválida/erro: final com <see cref="ScanReport.Error"/>.</item>
/// <item>Se o servidor parar de listar uma varredura em andamento (cancelada na tela), ela é interrompida.</item>
/// <item>Se o envio do final falhar, ele é reenviado quando a configuração listar a varredura de novo.</item>
/// </list>
/// </summary>
public sealed class ScanManager(IHostProber prober, IServerClient server, TimeProvider time, ILogger<ScanManager> log)
{
    public const int ParallelHosts = 64;
    public const int MaxPorts = 32;

    /// <summary>Intervalo dos envios parciais.</summary>
    public TimeSpan ReportEvery { get; init; } = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _gate = new(ParallelHosts);
    private readonly LogThrottle _throttle = new(time, TimeSpan.FromMinutes(2));
    private readonly Lock _lock = new();
    private readonly HashSet<Guid> _seen = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _running = [];
    private readonly Dictionary<Guid, ScanReport> _unsentFinal = [];
    private readonly HashSet<Task> _tasks = [];

    /// <summary>Chamado a cada configuração baixada. Não bloqueia: as varreduras rodam em segundo plano.</summary>
    public void Apply(IReadOnlyList<ScanRequest>? scans, CancellationToken ct)
    {
        var listed = (scans ?? []).Where(s => s is not null).ToList();
        var ids = listed.Select(s => s.Id).ToHashSet();
        lock (_lock)
        {
            foreach (var (id, cts) in _running)
            {
                if (ids.Contains(id) || cts.IsCancellationRequested) continue;
                log.LogInformation("Varredura {Id} cancelada (não está mais pedida pelo servidor)", id);
                cts.Cancel();
            }
            foreach (var id in _unsentFinal.Keys.Where(id => !ids.Contains(id)).ToList())
                _unsentFinal.Remove(id);

            foreach (var scan in listed)
            {
                if (_unsentFinal.Remove(scan.Id, out var final))
                    Track(Task.Run(() => SendFinalAsync(scan.Id, final, ct), CancellationToken.None));
                if (!_seen.Add(scan.Id)) continue;

                var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _running[scan.Id] = cts;
                Track(Task.Run(() => RunAsync(scan, cts), CancellationToken.None));
            }
        }
    }

    /// <summary>Espera as varreduras e envios em curso (parada do serviço e testes).</summary>
    public Task WaitForAllAsync()
    {
        lock (_lock) return Task.WhenAll(_tasks.ToArray());
    }

    private void Track(Task task)
    {
        _tasks.Add(task);
        task.ContinueWith(t => { lock (_lock) _tasks.Remove(t); }, TaskScheduler.Default);
    }

    private async Task RunAsync(ScanRequest scan, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            var final = await ScanAsync(scan, ct);
            if (final is not null) await SendFinalAsync(scan.Id, final, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            log.LogInformation("Varredura {Target} interrompida", scan.Target);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Erro inesperado na varredura {Target}", scan.Target);
        }
        finally
        {
            lock (_lock) _running.Remove(scan.Id);
            cts.Dispose();
        }
    }

    /// <summary>Executa a varredura enviando parciais; devolve o relatório final.</summary>
    private async Task<ScanReport> ScanAsync(ScanRequest scan, CancellationToken ct)
    {
        if (!Discovery.TryExpand(scan.Target, out var ips, out var error))
        {
            log.LogWarning("Varredura {Target} recusada: {Error}", scan.Target, error);
            return new ScanReport(true, 0, 0, error, []);
        }

        var ports = SanitizePorts(scan.Ports);
        var snmp = scan.Snmp ?? new SnmpSettings("public");
        var found = new ConcurrentDictionary<IPAddress, DiscoveredHost>();
        var scanned = 0;
        var sw = Stopwatch.StartNew();
        log.LogInformation("Varredura {Target} iniciada: {Total} endereço(s), {Ports} porta(s) TCP", scan.Target, ips.Count, ports.Count);

        ScanReport Build(bool completed) => new(completed, Volatile.Read(ref scanned), ips.Count, null,
            found.Values.OrderBy(h => Key(h.Ip)).ToList());

        try
        {
            var probing = Task.WhenAll(ips.Select(ip => ProbeOneAsync(ip, ports, snmp, found, () => Interlocked.Increment(ref scanned), ct)));
            while (true)
            {
                using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var delay = Task.Delay(ReportEvery, time, delayCts.Token);
                if (await Task.WhenAny(probing, delay) == probing) { delayCts.Cancel(); break; }
                ct.ThrowIfCancellationRequested();
                await TrySendAsync(scan.Id, Build(false), ct);
            }
            await probing;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            log.LogError(ex, "Erro na varredura {Target}", scan.Target);
            return Build(true) with { Error = "Erro na varredura: " + ex.Message };
        }

        log.LogInformation("Varredura {Target}: {Found} equipamentos encontrados em {Seconds:0} s",
            scan.Target, found.Count, sw.Elapsed.TotalSeconds);
        return Build(true);
    }

    private async Task ProbeOneAsync(IPAddress ip, IReadOnlyList<int> ports, SnmpSettings snmp,
        ConcurrentDictionary<IPAddress, DiscoveredHost> found, Action done, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (await prober.ProbeAsync(ip, ports, snmp, ct) is { } host) found[ip] = host;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            log.LogDebug("Varredura: erro ao testar {Ip}: {Error}", ip, ex.Message);
        }
        finally
        {
            _gate.Release();
            done();
        }
    }

    private async Task SendFinalAsync(Guid id, ScanReport final, CancellationToken ct)
    {
        if (await TrySendAsync(id, final, ct)) return;
        if (ct.IsCancellationRequested) return;
        lock (_lock) _unsentFinal[id] = final; // reenvia quando a configuração listar a varredura de novo
    }

    private async Task<bool> TrySendAsync(Guid id, ScanReport report, CancellationToken ct)
    {
        try
        {
            await server.SendScanReportAsync(id, report, ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
        catch (Exception ex)
        {
            if (_throttle.ShouldLog("scan-report"))
                log.LogWarning("Não foi possível enviar o resultado da varredura ao servidor: {Error}", ex.Message);
            return false;
        }
    }

    /// <summary>Portas válidas, sem repetição, no máximo <see cref="MaxPorts"/>. Lista ausente = portas padrão; vazia = só ping.</summary>
    public static IReadOnlyList<int> SanitizePorts(IReadOnlyList<int>? ports) =>
        (ports ?? Discovery.DefaultPorts).Where(p => p is > 0 and <= 65535).Distinct().Take(MaxPorts).ToList();

    private static uint Key(string ip)
    {
        var b = IPAddress.Parse(ip).GetAddressBytes();
        return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
    }
}

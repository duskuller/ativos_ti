using Microsoft.Extensions.Options;
using NetMap.Agent.Server;

namespace NetMap.Agent;

/// <summary>
/// Serviço em segundo plano: baixa a configuração a cada 30 s, roda os ciclos de checagem
/// sem sobreposição e envia mudanças + snapshot completo (heartbeat) ao servidor.
/// Erros de rede nunca derrubam o serviço.
/// </summary>
public sealed class MonitorWorker(
    MonitorEngine engine,
    IServerClient server,
    IOptions<AgentOptions> options,
    TimeProvider time,
    ILogger<MonitorWorker> log) : BackgroundService
{
    private readonly AgentOptions _o = options.Value;
    private readonly LogThrottle _throttle = new(time, TimeSpan.FromMinutes(2));
    private readonly TaskCompletionSource _firstConfig = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _sending = Task.CompletedTask;
    private DateTimeOffset _lastSnapshot = DateTimeOffset.MinValue;
    private bool _serverDown;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        log.LogInformation("NetMap Agent {Version} iniciado. Servidor: {Url}", AgentVersion.Current, _o.ServerUrl);
        try
        {
            await Task.WhenAll(ConfigLoopAsync(ct), CheckLoopAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            await engine.WaitForBackgroundAsync().WaitAsync(TimeSpan.FromSeconds(5)).ContinueWith(_ => { });
        }
    }

    private async Task ConfigLoopAsync(CancellationToken ct)
    {
        var backoff = TimeSpan.FromSeconds(2);
        var every = TimeSpan.FromSeconds(Math.Max(5, _o.ConfigIntervalSeconds));
        while (!ct.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                var cfg = await server.GetConfigAsync(ct);
                engine.ApplyConfig(cfg);
                _firstConfig.TrySetResult();
                ServerOk();
                backoff = TimeSpan.FromSeconds(2);
                wait = every;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                ServerFailed("config", "Não foi possível obter a configuração do servidor", ex);
                // Sem configuração ainda: tenta de novo com espera crescente (2, 4, 8... até 30 s).
                wait = engine.Config is null ? backoff : every;
                backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, every.TotalSeconds));
            }
            await Task.Delay(wait, time, ct);
        }
    }

    private async Task CheckLoopAsync(CancellationToken ct)
    {
        await _firstConfig.Task.WaitAsync(ct);
        var snapshotEvery = TimeSpan.FromSeconds(Math.Max(5, _o.SnapshotIntervalSeconds));

        while (!ct.IsCancellationRequested)
        {
            var interval = TimeSpan.FromSeconds(engine.Config!.CheckIntervalSeconds);
            var start = time.GetUtcNow();
            try
            {
                await engine.RunCycleAsync(ct);
                StartSendIfIdle(time.GetUtcNow() - _lastSnapshot >= snapshotEvery, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                log.LogError(ex, "Erro inesperado no ciclo de checagem");
            }

            // Próximo ciclo no próximo "tique"; se este ciclo demorou mais que o intervalo, pula os tiques perdidos.
            var elapsed = time.GetUtcNow() - start;
            var delay = interval - TimeSpan.FromTicks(elapsed.Ticks % interval.Ticks);
            if (elapsed >= interval && _throttle.ShouldLog("slow"))
                log.LogWarning("Ciclo de checagem levou {Elapsed:0.0} s (intervalo {Interval} s); ciclos pulados",
                    elapsed.TotalSeconds, interval.TotalSeconds);
            await Task.Delay(delay, time, ct);
        }
    }

    /// <summary>Envia em segundo plano para não atrasar as checagens; se o envio anterior ainda está em curso, espera o próximo ciclo.</summary>
    private void StartSendIfIdle(bool snapshotDue, CancellationToken ct)
    {
        if (!_sending.IsCompleted) return;
        var report = snapshotDue ? engine.BuildSnapshot() : engine.BuildChanges();
        if (report is null) return;
        if (snapshotDue) _lastSnapshot = time.GetUtcNow();
        _sending = SendAsync(report, ct);
    }

    private async Task SendAsync(PendingReport report, CancellationToken ct)
    {
        try
        {
            await server.SendReportAsync(report.Report, ct);
            MonitorEngine.MarkSent(report);
            ServerOk();
            log.LogDebug("Relatório enviado ({Kind}, {Count} leitura(s))",
                report.Report.IsFullSnapshot ? "completo" : "mudanças", report.Report.Readings.Count);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // Mudanças continuam pendentes e vão no próximo envio.
            if (report.Report.IsFullSnapshot) _lastSnapshot = DateTimeOffset.MinValue;
            ServerFailed("report", "Não foi possível enviar o relatório ao servidor", ex);
        }
    }

    private void ServerOk()
    {
        if (!_serverDown) return;
        _serverDown = false;
        _throttle.Reset("config");
        _throttle.Reset("report");
        log.LogInformation("Comunicação com o servidor restabelecida");
    }

    private void ServerFailed(string key, string message, Exception ex)
    {
        _serverDown = true;
        if (_throttle.ShouldLog(key))
            log.LogWarning("{Message}: {Error}", message, ex.InnerException?.Message is { } inner ? $"{ex.Message} ({inner})" : ex.Message);
    }
}

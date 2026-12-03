using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

/// <summary>
/// Vigia: se o agente parar de mandar sinal por mais de 90 s, avisa (uma vez) e atualiza
/// os painéis para mostrar "Monitoramento parado" — nunca um verde enganoso.
/// </summary>
public sealed class AgentWatchdog(IServiceScopeFactory scopes, StatusBroadcaster broadcaster,
    NotificationQueue notifications, IConfiguration config, ILogger<AgentWatchdog> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (config.GetValue<bool>("Demo:Enabled")) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                var now = DateTimeOffset.UtcNow;
                var limit = now - DashboardBuilder.AgentOfflineAfter;
                var stale = await db.Agents.Where(a => !a.MarkedOffline && a.LastSeen != null && a.LastSeen < limit)
                    .ToListAsync(ct);
                foreach (var a in stale)
                {
                    a.MarkedOffline = true;
                    notifications.Enqueue(new NotifyEvent(a.TenantId, NotifyKind.AgentOffline, "",
                        "MONITORAMENTO PARADO",
                        $"O agente \"{a.Name}\" não envia sinal desde {a.LastSeen!.Value.ToOffset(TimeSpan.FromHours(-3)):HH:mm}. " +
                        "Verifique o serviço \"Ativos TI - Agente\" e a rede do servidor.", now));
                    broadcaster.RequestUpdate(a.TenantId);
                }
                if (stale.Count > 0) await db.SaveChangesAsync(ct);
                // Auto-correção: abre/fecha intervalos sem monitoramento conforme o estado real dos agentes.
                await MonitoringGapRecorder.ReconcileAsync(db, now, ct, log);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Falha no vigia de agentes");
            }

            // SLA: incidentes abertos de equipamento excluído/desativado/fora do escopo viram cancelados (gravado).
            // Conciliação de segurança: as telas de cadastro já cancelam na hora. Escopo próprio e try/catch próprio.
            try
            {
                using var scope = scopes.CreateScope();
                await SlaCancellation.ReconcileAsync(scope.ServiceProvider.GetRequiredService<AppDb>(), DateTimeOffset.UtcNow, ct, log);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "SLA: falha ao conciliar incidentes cancelados");
            }
        }
    }
}

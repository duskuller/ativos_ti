using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

/// <summary>
/// A cada 30 s lê no MeshCentral quais computadores estão ligados, quem está logado e quem está acessando.
/// Só fala com o MeshCentral (não pinga PCs). Se ele estiver fora, mantém o último estado e avisa no log uma vez.
/// </summary>
public sealed class RemoteStatusPoller(IServiceScopeFactory scopes, RemoteService remote, ILogger<RemoteStatusPoller> log) : BackgroundService
{
    public static string? LastProblem { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                var tenants = await db.Tenants.AsNoTracking().Where(t => t.MeshGroupId != null).Select(t => t.Id).ToListAsync(ct);
                foreach (var t in tenants)
                {
                    using var ts = scopes.CreateScope();
                    var tdb = ts.ServiceProvider.GetRequiredService<AppDb>();
                    await remote.SyncAsync(tdb, t, DateTimeOffset.UtcNow, ct);
                }
                if (LastProblem is not null) log.LogInformation("Acesso remoto: MeshCentral respondendo de novo.");
                LastProblem = null;
            }
            catch (MeshUnavailableException ex)
            {
                if (LastProblem != ex.Message) log.LogWarning("Acesso remoto: {Problema}", ex.Message);
                LastProblem = ex.Message;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Acesso remoto: falha ao sincronizar com o MeshCentral");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}

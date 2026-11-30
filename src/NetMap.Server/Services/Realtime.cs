using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

/// <summary>Hub de tempo real. Cada navegador entra no grupo da sua empresa e recebe "snapshot".</summary>
[Authorize]
public sealed class StatusHub : Hub
{
    public static string Group(Guid tenantId) => $"t:{tenantId}";

    /// <summary>TVs ficam num grupo ligado ao token atual: trocar o link corta o tempo real das TVs antigas na hora.</summary>
    public static string TvGroup(Guid tenantId, string tvFingerprint) => $"t:{tenantId}:tv:{tvFingerprint}";

    public override async Task OnConnectedAsync()
    {
        if (Guid.TryParse(Context.User?.FindFirstValue(Claims.Tenant), out var tenant))
        {
            var tvk = Context.User?.FindFirstValue(SessionValidation.TvKeyClaim);
            await Groups.AddToGroupAsync(Context.ConnectionId, string.IsNullOrEmpty(tvk) ? Group(tenant) : TvGroup(tenant, tvk));
        }
        await base.OnConnectedAsync();
    }
}

/// <summary>
/// Envia o painel atualizado aos navegadores. Agrupa pedidos próximos (300 ms)
/// para não recalcular o painel a cada leitura individual.
/// </summary>
public sealed class StatusBroadcaster(
    IServiceScopeFactory scopes,
    IHubContext<StatusHub> hub,
    ILogger<StatusBroadcaster> log)
{
    private readonly ConcurrentDictionary<Guid, byte> _pending = new();

    public void RequestUpdate(Guid tenantId)
    {
        if (!_pending.TryAdd(tenantId, 0)) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(300);
            _pending.TryRemove(tenantId, out _);
            try
            {
                using var scope = scopes.CreateScope();
                scope.ServiceProvider.GetRequiredService<TenantContext>().Use(tenantId);
                var snapshot = await scope.ServiceProvider.GetRequiredService<DashboardBuilder>().BuildAsync(tenantId);
                var tvToken = await scope.ServiceProvider.GetRequiredService<AppDb>().Tenants
                    .Where(t => t.Id == tenantId).Select(t => t.TvToken).FirstAsync();
                await hub.Clients.Groups(StatusHub.Group(tenantId),
                    StatusHub.TvGroup(tenantId, SessionValidation.TvFingerprint(tvToken))).SendAsync("snapshot", snapshot);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Falha ao enviar atualização do painel");
            }
        });
    }
}

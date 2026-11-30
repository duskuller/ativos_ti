using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Server.Endpoints;

/// <summary>Rotas usadas pelo agente coletor (autenticação pela chave no cabeçalho X-Agent-Key).</summary>
public static class AgentEndpoints
{
    public const string AgentItem = "agent";

    public static void MapAgentApi(this WebApplication app)
    {
        var g = app.MapGroup("/api/agent").AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var key = http.Request.Headers["X-Agent-Key"].ToString();
            if (string.IsNullOrWhiteSpace(key)) return Results.Unauthorized();
            var db = http.RequestServices.GetRequiredService<AppDb>();
            var hash = Keys.Hash(key);
            var agent = await db.Agents.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.KeyHash == hash);
            if (agent is null) return Results.Unauthorized();
            http.Items[Claims.Tenant] = agent.TenantId;
            http.Items[AgentItem] = agent;
            return await next(ctx);
        });

        g.MapGet("/config", async (AppDb db, HttpContext http, IConfiguration config) =>
        {
            var agent = (Agent)http.Items[AgentItem]!;
            var devices = await db.Devices.AsNoTracking().Include(d => d.Site)
                .Where(d => d.TenantId == agent.TenantId && d.Enabled).ToListAsync();
            var byId = devices.ToDictionary(d => d.Id);
            var gateways = devices.Where(d => d.Site?.GatewayDeviceId == d.Id).Select(d => d.Id).ToHashSet();

            static SnmpSettings? Snmp(Device d) =>
                d.SnmpEnabled ? new SnmpSettings(string.IsNullOrWhiteSpace(d.SnmpCommunity) ? "public" : d.SnmpCommunity!, d.SnmpVersion) : null;

            var list = devices.Select(d =>
            {
                UplinkPort? uplink = null;
                if (d.UplinkSwitchId is { } sid && !string.IsNullOrWhiteSpace(d.UplinkPort) &&
                    byId.TryGetValue(sid, out var sw) && Snmp(sw) is { } swSnmp)
                    uplink = new UplinkPort(sw.Ip, swSnmp, d.UplinkPort!, sw.Name);
                return new AgentDevice(d.Id, d.Name, d.Ip, d.Category, d.Method, d.TcpPort, gateways.Contains(d.Id), Snmp(d), uplink);
            }).ToList();

            var m = config.GetSection("Monitoring");
            return Results.Ok(new AgentConfig(
                m.GetValue("CheckIntervalSeconds", 5),
                m.GetValue("FailuresToDown", 3),
                m.GetValue("SuccessesToUp", 2),
                m.GetValue("PrinterSnmpIntervalSeconds", 60),
                m.GetValue("DegradedLossPercent", 20.0),
                m.GetValue("DegradedLatencyMs", 300),
                list));
        });

        g.MapPost("/report", async (AgentReport report, AppDb db, HttpContext http, IngestionService ingestion,
            NotificationQueue notifications, StatusBroadcaster broadcaster) =>
        {
            var agent = await db.Agents.FirstAsync(a => a.Id == ((Agent)http.Items[AgentItem]!).Id);
            var wasOffline = agent.MarkedOffline || agent.LastSeen is null;
            agent.LastSeen = DateTimeOffset.UtcNow;
            agent.Version = report.AgentVersion;
            if (agent.MarkedOffline)
            {
                agent.MarkedOffline = false;
                notifications.Enqueue(new NotifyEvent(agent.TenantId, NotifyKind.AgentOnline, "",
                    "Monitoramento retomado", $"O agente \"{agent.Name}\" voltou a enviar sinal.", DateTimeOffset.UtcNow));
            }
            await db.SaveChangesAsync();

            await ingestion.IngestAsync(agent.TenantId, report.Readings ?? []);
            if (wasOffline) broadcaster.RequestUpdate(agent.TenantId);
            return Results.Ok(new { ok = true });
        });
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Server.Endpoints;

/// <summary>Rotas usadas pelo agente coletor (autenticação pela chave no cabeçalho X-Agent-Key).</summary>
public static class AgentEndpoints
{
    public const string AgentItem = "agent";

    /// <summary>Limites de um relatório (protege o servidor compartilhado no SaaS).</summary>
    public const int MaxReadingsPerReport = 50_000;

    /// <summary>Corta textos vindos do agente em tamanhos razoáveis (sem rejeitar o relatório inteiro).</summary>
    internal static DeviceReading Sanitize(DeviceReading r)
    {
        static string? Cut(string? s, int max) => s is null || s.Length <= max ? s : s[..max];
        var d = r.Details;
        // "with": mantém todos os outros campos (serviços, recursos, nobreak, sistema...). Até a 1.1.17 isto montava um
        // DeviceDetails novo só com os 3 primeiros campos e o resto se perdia.
        if (d is not null)
            d = d with
            {
                PrinterAlerts = d.PrinterAlerts?.Take(20).Select(a => Cut(a, 200)!).ToList(),
                Supplies = d.Supplies?.Take(32).Select(x => x with { Name = Cut(x.Name, 100) ?? "" }).ToList(),
                PortDiagnosis = Cut(d.PortDiagnosis, 500),
                Services = d.Services?.Take(64).Select(x => x with { Name = Cut(x.Name, 100) ?? "" }).ToList(),
                Traffic = SanitizeTraffic(d.Traffic),
            };
        return r with { Reason = Cut(r.Reason, 500), Details = d };
    }

    private static string? Cut(string? s, int max) => s is null || s.Length <= max ? s : s[..max];

    internal static SnmpSettings? SnmpOf(Device d) =>
        d.SnmpEnabled ? new SnmpSettings(string.IsNullOrWhiteSpace(d.SnmpCommunity) ? "public" : d.SnmpCommunity!, d.SnmpVersion) : null;

    /// <summary>Onde o agente lê o tráfego do link: porta do roteador/firewall escolhido (ou do próprio link), com SNMP.</summary>
    internal static TrafficSource? TrafficSourceFor(Device d, IReadOnlyDictionary<Guid, Device> byId)
    {
        if (!d.IsLink || string.IsNullOrWhiteSpace(d.TrafficInterface)) return null;
        var src = d.TrafficDeviceId is { } tid ? byId.GetValueOrDefault(tid) : d;
        return src is { Enabled: true } && SnmpOf(src) is { } snmp ? new TrafficSource(src.Ip, snmp, d.TrafficInterface.Trim()) : null;
    }

    private static bool ValidMbps(double v) => double.IsFinite(v) && v >= 0 && v <= TrafficRules.MaxMbps;

    private static LinkTraffic? SanitizeTraffic(LinkTraffic? t) =>
        t is null || !ValidMbps(t.InMbps) || !ValidMbps(t.OutMbps) ? null
            : t with
            {
                SpeedMbps = t.SpeedMbps is { } sp && ValidMbps(sp) && sp > 0 ? sp : null,
                Interface = Cut(t.Interface, TrafficRules.MaxInterfaceLength),
            };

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
            var scope = await MonitoringScope.LoadAsync(db, agent.TenantId);
            var all = await db.Devices.AsNoTracking().Include(d => d.Site).Include(d => d.Services)
                .Where(d => d.TenantId == agent.TenantId && d.Enabled).ToListAsync();
            // Switches de uplink continuam disponíveis para o diagnóstico de porta, mesmo se o tipo não for monitorado.
            var allById = all.ToDictionary(d => d.Id);
            var devices = all.Where(scope.IsMonitored).ToList();
            var byId = allById;
            var gateways = devices.Where(d => d.IsLink).Select(d => d.Id).ToHashSet(); // links da filial (pode haver vários)
            // Equipamentos de onde algum link lê o tráfego: mandam a lista de portas para a tela.
            var trafficSources = devices.Where(d => d.IsLink && d.TrafficDeviceId is not null).Select(d => d.TrafficDeviceId!.Value).ToHashSet();

            static SnmpSettings? Snmp(Device d) => SnmpOf(d);

            var list = devices.Select(d =>
            {
                UplinkPort? uplink = null;
                if (d.UplinkSwitchId is { } sid && !string.IsNullOrWhiteSpace(d.UplinkPort) &&
                    byId.TryGetValue(sid, out var sw) && Snmp(sw) is { } swSnmp)
                    uplink = new UplinkPort(sw.Ip, swSnmp, d.UplinkPort!, sw.Name);
                var services = d.Services.Count == 0 ? null
                    : d.Services.OrderBy(x => x.Order).Select(x => new ServiceCheck(x.Name, x.Port)).ToList();
                var resources = d.MonitorResources && d.SnmpEnabled ? new ResourceLimits(d.CpuLimit, d.MemoryLimit, d.DiskLimit) : null;
                // Leituras especiais por SNMP (nobreak e sensor de temperatura).
                SensorSettings? sensor = !d.SnmpEnabled ? null : d.Category switch
                {
                    DeviceCategory.Ups => new SensorSettings(SensorKind.Ups, WarnBelow: d.UpsWarnBelowPercent),
                    DeviceCategory.TemperatureSensor when !string.IsNullOrWhiteSpace(d.SensorOid) =>
                        new SensorSettings(SensorKind.Temperature, d.SensorOid, d.SensorDivisor, d.TempWarnAbove, d.TempCriticalAbove),
                    _ => null,
                };
                // Velocidade do link: porta do roteador/firewall (ou do próprio link) com SNMP.
                var traffic = TrafficSourceFor(d, byId);
                var listInterfaces = d.SnmpEnabled && (trafficSources.Contains(d.Id) || d.IsLink
                    || d.Category is DeviceCategory.Firewall or DeviceCategory.Link or DeviceCategory.Switch);
                return new AgentDevice(d.Id, d.Name, d.Ip, CategoryInfo.ForAgent(d.Category), d.Method, d.TcpPort, gateways.Contains(d.Id), Snmp(d), uplink,
                    services, resources, sensor, traffic, listInterfaces);
            }).ToList();

            // Varreduras pedidas na tela: entrega as pendentes/em andamento; as esquecidas há 30 min viram falha.
            var now = DateTimeOffset.UtcNow;
            var jobs = await db.ScanJobs.Where(j => j.TenantId == agent.TenantId &&
                (j.Status == ScanStatus.Pending || j.Status == ScanStatus.Running)).ToListAsync();
            foreach (var j in jobs.Where(j => now - j.CreatedAt > TimeSpan.FromMinutes(30)))
            {
                j.Status = ScanStatus.Failed;
                j.Error = "O agente não terminou a varredura a tempo (versão antiga do agente ou sem comunicação).";
                j.FinishedAt = now;
            }
            foreach (var j in jobs.Where(j => j.Status == ScanStatus.Pending)) { j.Status = ScanStatus.Running; j.StartedAt = now; }
            await db.SaveChangesAsync();
            var scans = jobs.Where(j => j.Status == ScanStatus.Running)
                .Select(j => new ScanRequest(j.Id, j.Target, Discovery.DefaultPorts, new SnmpSettings("public"))).ToList();

            var m = config.GetSection("Monitoring");
            return Results.Ok(new AgentConfig(
                m.GetValue("CheckIntervalSeconds", 5),
                m.GetValue("FailuresToDown", 3),
                m.GetValue("SuccessesToUp", 2),
                m.GetValue("PrinterSnmpIntervalSeconds", 60),
                m.GetValue("DegradedLossPercent", 20.0),
                m.GetValue("DegradedLatencyMs", 300),
                list,
                scans.Count > 0 ? scans : null,
                SystemInfoIntervalSeconds: Math.Max(300, m.GetValue("SystemInfoIntervalSeconds", 3600))));
        });

        g.MapPost("/scans/{id:guid}", async (Guid id, ScanReport report, AppDb db, HttpContext http) =>
        {
            var agent = (Agent)http.Items[AgentItem]!;
            var job = await db.ScanJobs.FirstOrDefaultAsync(j => j.Id == id && j.TenantId == agent.TenantId);
            if (job is null) return Results.NotFound();
            if (job.Status is ScanStatus.Done or ScanStatus.Failed) return Results.Ok(new { ok = true });
            var hosts = (report.Hosts ?? []).Take(Discovery.MaxHosts)
                .Where(h => HostValidation.IsValidTarget(h.Ip))
                .Select(h => h with
                {
                    Hostname = Cut(h.Hostname, 120), SnmpSysName = Cut(h.SnmpSysName, 120), SnmpSysDescr = Cut(h.SnmpSysDescr, 300),
                    OpenPorts = (h.OpenPorts ?? []).Where(p => p is > 0 and < 65536).Distinct().Take(32).ToList(),
                }).ToList();
            job.ResultsJson = JsonSerializer.Serialize(hosts, JsonDefaults.Options);
            job.Scanned = Math.Clamp(report.Scanned, 0, Discovery.MaxHosts + 2);
            if (report.Total > 0) job.Total = Math.Min(report.Total, Discovery.MaxHosts + 2);
            if (report.Completed)
            {
                job.Status = string.IsNullOrWhiteSpace(report.Error) ? ScanStatus.Done : ScanStatus.Failed;
                job.Error = Cut(report.Error, 300);
                job.FinishedAt = DateTimeOffset.UtcNow;
            }
            await db.SaveChangesAsync();
            return Results.Ok(new { ok = true });
        });

        // Portas lidas por SNMP (agente 1.1.18+), para a tela escolher a porta do link.
        g.MapPost("/interfaces", async (InterfaceReport report, AppDb db, HttpContext http) =>
        {
            var agent = (Agent)http.Items[AgentItem]!;
            var items = (report.Devices ?? []).Where(x => x is not null).Take(2000).ToList();
            var ids = items.Select(x => x.DeviceId).ToHashSet();
            var states = await db.DeviceStates.Where(s => s.TenantId == agent.TenantId && ids.Contains(s.DeviceId)).ToDictionaryAsync(s => s.DeviceId);
            var now = DateTimeOffset.UtcNow;
            foreach (var x in items)
            {
                if (!states.TryGetValue(x.DeviceId, out var st)) continue; // equipamento de outro cliente ou sem leitura ainda
                var list = (x.Interfaces ?? []).Where(i => i is not null && !string.IsNullOrWhiteSpace(i.Name))
                    .Take(512)
                    .Select(i => new NetInterface(i.Index, Cut(i.Name.Trim(), TrafficRules.MaxInterfaceLength)!,
                        Cut(i.Alias?.Trim(), TrafficRules.MaxInterfaceLength),
                        i.SpeedMbps is { } sp && double.IsFinite(sp) && sp > 0 && sp <= TrafficRules.MaxMbps ? sp : null, i.Up))
                    .ToList();
                st.InterfacesJson = JsonSerializer.Serialize(list, JsonDefaults.Options);
                st.InterfacesAt = now;
            }
            await db.SaveChangesAsync();
            return Results.Ok(new { ok = true });
        });

        g.MapPost("/report", async (AgentReport report, AppDb db, HttpContext http, IngestionService ingestion,
            NotificationQueue notifications, StatusBroadcaster broadcaster, ILoggerFactory loggers) =>
        {
            var readings = report.Readings ?? [];
            if (readings.Count > MaxReadingsPerReport)
                return Results.Json(new { error = $"Relatório com leituras demais (máximo {MaxReadingsPerReport})." }, statusCode: 413);
            var agent = await db.Agents.FirstAsync(a => a.Id == ((Agent)http.Items[AgentItem]!).Id);
            var wasOffline = agent.MarkedOffline || agent.LastSeen is null;
            agent.LastSeen = DateTimeOffset.UtcNow;
            agent.Version = report.AgentVersion is { Length: > 64 } v ? v[..64] : report.AgentVersion;
            if (agent.MarkedOffline)
            {
                agent.MarkedOffline = false;
                notifications.Enqueue(new NotifyEvent(agent.TenantId, NotifyKind.AgentOnline, "",
                    "Monitoramento retomado", $"O agente \"{agent.Name}\" voltou a enviar sinal.", DateTimeOffset.UtcNow));
            }
            await db.SaveChangesAsync();
            if (wasOffline)
            {
                // Caminho rápido; se falhar, o vigia fecha o intervalo no próximo ciclo.
                try { await MonitoringGapRecorder.CloseAsync(db, agent.TenantId, DateTimeOffset.UtcNow, CancellationToken.None); }
                catch (Exception ex)
                {
                    db.ChangeTracker.Clear();
                    loggers.CreateLogger("AgentEndpoints").LogError(ex, "Falha ao fechar intervalo sem monitoramento (o vigia corrige)");
                }
            }

            await ingestion.IngestAsync(agent.TenantId, readings.Select(Sanitize).ToList());
            if (wasOffline) broadcaster.RequestUpdate(agent.TenantId);
            return Results.Ok(new { ok = true });
        });
    }
}

using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Server.Endpoints;

/// <summary>Configuração de servidores: serviços (portas) e limites de CPU, memória e disco.</summary>
public static class ServersEndpoints
{
    public sealed record ServiceInput(string Name, int Port);
    public sealed record ServerConfigInput(IReadOnlyList<ServiceInput>? Services, bool MonitorResources, int CpuLimit, int MemoryLimit, int DiskLimit);

    public sealed record SensorInput(int UpsWarnBelowPercent, string? Oid, double Divisor, double WarnAbove, double CriticalAbove);

    public const int MaxServices = 20;

    /// <summary>Serviços comuns para sugerir na tela.</summary>
    public static readonly object[] CommonServices =
    [
        new { name = "Área de trabalho remota (RDP)", port = 3389 }, new { name = "Compartilhamento de arquivos (SMB)", port = 445 },
        new { name = "SQL Server", port = 1433 }, new { name = "MySQL", port = 3306 }, new { name = "PostgreSQL", port = 5432 },
        new { name = "Oracle", port = 1521 }, new { name = "Web (HTTPS)", port = 443 }, new { name = "Web (HTTP)", port = 80 },
        new { name = "Active Directory (LDAP)", port = 389 }, new { name = "DNS", port = 53 }, new { name = "SSH", port = 22 },
        new { name = "E-mail (SMTP)", port = 25 }, new { name = "Impressão (spooler)", port = 9100 },
    ];

    public static void MapServers(this WebApplication app)
    {
        var admin = app.MapGroup("/api").RequireAuthorization("admin");

        // Nobreak e sensor de temperatura (leitura por SNMP).
        admin.MapGet("/devices/{id:guid}/sensor", async (Guid id, AppDb db) =>
        {
            var d = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            return d is null ? Results.NotFound() : Results.Ok(new
            {
                d.Id, d.Name, d.Category, d.SnmpEnabled, d.UpsWarnBelowPercent, oid = d.SensorOid, divisor = d.SensorDivisor,
                warnAbove = d.TempWarnAbove, criticalAbove = d.TempCriticalAbove,
            });
        });

        admin.MapPut("/devices/{id:guid}/sensor", async (Guid id, SensorInput input, AppDb db, StatusBroadcaster b) =>
        {
            var d = await db.Devices.FirstOrDefaultAsync(x => x.Id == id);
            if (d is null) return Results.NotFound();
            if (ValidateSensor(input) is { } err) return Results.BadRequest(new { error = err });
            d.UpsWarnBelowPercent = input.UpsWarnBelowPercent;
            d.SensorOid = string.IsNullOrWhiteSpace(input.Oid) ? null : input.Oid.Trim().TrimStart('.');
            d.SensorDivisor = input.Divisor;
            (d.TempWarnAbove, d.TempCriticalAbove) = (input.WarnAbove, input.CriticalAbove);
            await db.SaveChangesAsync();
            b.RequestUpdate(d.TenantId);
            return Results.NoContent();
        });

        admin.MapGet("/servers/config/{id:guid}", async (Guid id, AppDb db) =>
        {
            var d = await db.Devices.AsNoTracking().Include(x => x.Services).FirstOrDefaultAsync(x => x.Id == id);
            if (d is null) return Results.NotFound();
            return Results.Ok(new
            {
                d.Id, d.Name, d.SnmpEnabled, d.MonitorResources, d.CpuLimit, d.MemoryLimit, d.DiskLimit,
                services = d.Services.OrderBy(x => x.Order).Select(x => new { x.Name, x.Port }),
                common = CommonServices,
            });
        });

        admin.MapPut("/servers/config/{id:guid}", async (Guid id, ServerConfigInput input, AppDb db, StatusBroadcaster b) =>
        {
            var d = await db.Devices.Include(x => x.Services).FirstOrDefaultAsync(x => x.Id == id);
            if (d is null) return Results.NotFound();
            if (Validate(input) is { } err) return Results.BadRequest(new { error = err });
            if (input.MonitorResources && !d.SnmpEnabled)
                return Results.BadRequest(new { error = "Para ler CPU, memória e disco, ative o SNMP no cadastro do equipamento." });
            db.DeviceServices.RemoveRange(d.Services);
            var order = 0;
            foreach (var s in input.Services ?? [])
                db.DeviceServices.Add(new DeviceService { TenantId = d.TenantId, DeviceId = d.Id, Name = s.Name.Trim(), Port = s.Port, Order = order++ });
            d.MonitorResources = input.MonitorResources;
            (d.CpuLimit, d.MemoryLimit, d.DiskLimit) = (input.CpuLimit, input.MemoryLimit, input.DiskLimit);
            await db.SaveChangesAsync();
            b.RequestUpdate(d.TenantId);
            return Results.NoContent();
        });
    }

    internal static string? ValidateSensor(SensorInput i)
    {
        if (i.UpsWarnBelowPercent is < 0 or > 100) return "Carga mínima do nobreak entre 0% e 100%.";
        if (!string.IsNullOrWhiteSpace(i.Oid) && !System.Text.RegularExpressions.Regex.IsMatch(i.Oid.Trim(), @"^\.?\d+(\.\d+){3,40}$"))
            return "OID inválido (ex.: 1.3.6.1.4.1.318.1.1.10.2.3.2.1.4.1).";
        if (i.Divisor is <= 0 or > 1000) return "Divisor inválido (use 1, 10 ou 100).";
        if (i.WarnAbove >= i.CriticalAbove) return "O limite de atenção deve ser menor que o crítico.";
        if (i.WarnAbove is < -20 or > 120 || i.CriticalAbove is < -20 or > 120) return "Limites de temperatura fora da faixa (−20 a 120 °C).";
        return null;
    }

    internal static string? Validate(ServerConfigInput i)
    {
        var services = i.Services ?? [];
        if (services.Count > MaxServices) return $"No máximo {MaxServices} serviços por servidor.";
        foreach (var s in services)
        {
            if (string.IsNullOrWhiteSpace(s.Name) || s.Name.Trim().Length > 60) return "Dê um nome a cada serviço (até 60 caracteres).";
            if (s.Port is < 1 or > 65535) return $"Porta inválida no serviço \"{s.Name.Trim()}\".";
        }
        if (services.GroupBy(s => s.Port).Any(g => g.Count() > 1)) return "Há serviços repetidos com a mesma porta.";
        // 0 = desligar aquele limite; senão entre 50% e 100%.
        foreach (var (v, n) in new[] { (i.CpuLimit, "CPU"), (i.MemoryLimit, "memória"), (i.DiskLimit, "disco") })
            if (v != 0 && v is < 50 or > 100) return $"Limite de {n} deve ficar entre 50% e 100% (ou 0 para não avisar).";
        return null;
    }
}

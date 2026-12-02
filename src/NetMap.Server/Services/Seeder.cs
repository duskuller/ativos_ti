using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>Cria a empresa e o primeiro administrador; no modo demonstração, também dados de exemplo.</summary>
public static class Seeder
{
    public static async Task RunAsync(IServiceProvider services, IConfiguration config, ILogger log)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        await db.Database.MigrateAsync();

        if (!await db.Users.AnyAsync())
        {
            var email = config["Admin:Email"] ?? "admin@ativosti.local";
            var password = config["Admin:Password"];
            if (string.IsNullOrWhiteSpace(password))
            {
                // 96 bits aleatórios (antes: 8 caracteres hex = 32 bits).
                password = "ativosti-" + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12))
                    .Replace('+', 'x').Replace('/', 'y');
                log.LogWarning("Admin:Password não configurado. Senha inicial gerada para {Email}: {Senha} — troque após o primeiro acesso.",
                    email, password);
            }
            var tenant = await db.Tenants.OrderBy(t => t.CreatedAt).FirstOrDefaultAsync() ?? db.Tenants.Add(new Tenant
            {
                Name = config["Admin:TenantName"] ?? "Minha Empresa",
            }).Entity;
            var user = new User
            {
                TenantId = tenant.Id, Email = email.Trim().ToLowerInvariant(), Name = "Administrador", Role = UserRole.Admin,
                // A senha inicial fica no arquivo de configuração: obriga a trocar no primeiro acesso.
                MustChangePassword = config.GetValue("Admin:RequirePasswordChange", true),
            };
            user.PasswordHash = new PasswordHasher<User>().HashPassword(user, password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            log.LogInformation("Administrador inicial criado: {Email}", email);
        }

        if (config.GetValue<bool>("Demo:Enabled"))
        {
            var tenant = await db.Tenants.OrderBy(t => t.CreatedAt).FirstAsync();
            if (!await db.Sites.AnyAsync(s => s.TenantId == tenant.Id))
            {
                DemoData.Seed(db, tenant.Id);
                await db.SaveChangesAsync();
                log.LogInformation("Dados de demonstração criados.");
            }
        }
    }
}

public static class DemoData
{
    private static readonly (string Name, string City, string Uf, double Lat, double Lon, bool Hq)[] Sites =
    [
        ("Matriz Fortaleza", "Fortaleza", "CE", -3.7319, -38.5267, true),
        ("Filial Recife", "Recife", "PE", -8.0476, -34.8770, false),
        ("Filial Natal", "Natal", "RN", -5.7945, -35.2110, false),
        ("Filial João Pessoa", "João Pessoa", "PB", -7.1195, -34.8450, false),
        ("Filial Salvador", "Salvador", "BA", -12.9714, -38.5014, false),
        ("Filial Maceió", "Maceió", "AL", -9.6658, -35.7350, false),
        ("Filial Aracaju", "Aracaju", "SE", -10.9472, -37.0731, false),
        ("Filial Teresina", "Teresina", "PI", -5.0892, -42.8019, false),
        ("Filial São Luís", "São Luís", "MA", -2.5307, -44.3068, false),
        ("Filial Campina Grande", "Campina Grande", "PB", -7.2307, -35.8817, false),
        ("Filial Juazeiro do Norte", "Juazeiro do Norte", "CE", -7.2131, -39.3151, false),
        ("Filial Petrolina", "Petrolina", "PE", -9.3891, -40.5030, false),
    ];

    private static readonly string[] Sectors = ["Financeiro", "Recepção", "Comercial", "RH", "Estoque", "Diretoria"];

    public static void Seed(AppDb db, Guid tenantId)
    {
        var now = DateTimeOffset.UtcNow;
        var rnd = new Random(42);
        var octet = 0;
        foreach (var s in Sites)
        {
            octet++;
            var site = new Site
            {
                TenantId = tenantId, Name = s.Name, City = s.City, State = s.Uf,
                Latitude = s.Lat, Longitude = s.Lon, IsHeadquarters = s.Hq,
            };
            db.Sites.Add(site);

            Device Add(string name, DeviceCategory cat, string ip, string? sector = null, bool critical = false)
            {
                var d = new Device
                {
                    TenantId = tenantId, SiteId = site.Id, Name = name, Category = cat, Ip = ip, Sector = sector,
                    IsCritical = critical, TcpPort = CategoryInfo.DefaultTcpPort(cat),
                    SnmpEnabled = cat is DeviceCategory.Printer or DeviceCategory.Switch or DeviceCategory.Link,
                    SnmpCommunity = "public",
                };
                d.State = new DeviceState
                {
                    DeviceId = d.Id, TenantId = tenantId, Status = DeviceStatus.Up,
                    LatencyMs = Math.Round(5 + rnd.NextDouble() * 40, 1), LossPercent = 0,
                    Since = now.AddDays(-3), LastUpdate = now,
                };
                db.Devices.Add(d);
                return d;
            }

            var net = $"10.{octet}.1";
            var gw = Add($"Link {(s.Hq ? "Principal" : s.City)}", DeviceCategory.Link, $"{net}.1", null, true);
            site.GatewayDeviceId = gw.Id;
            Add($"FW-{Short(s.City)}", DeviceCategory.Firewall, $"{net}.2", "TI", true);
            var sw = Add($"SW-{Short(s.City)}-01", DeviceCategory.Switch, $"{net}.3", "TI", true);
            if (s.Hq) Add($"SW-{Short(s.City)}-02", DeviceCategory.Switch, $"{net}.4", "TI", true);
            var printers = s.Hq ? 4 : 2;
            for (var i = 0; i < printers; i++)
            {
                var p = Add($"Impressora {Sectors[i % Sectors.Length]}", DeviceCategory.Printer, $"{net}.{50 + i}", Sectors[i % Sectors.Length]);
                p.UplinkSwitchId = sw.Id;
                p.UplinkPort = $"Gi1/0/{10 + i}";
            }
            var phones = s.Hq ? 8 : 4;
            for (var i = 0; i < phones; i++)
                Add($"Ramal {2000 + octet * 10 + i}", DeviceCategory.IpPhone, $"{net}.{100 + i}", Sectors[i % Sectors.Length]);
            Add($"AP-{Short(s.City)}", DeviceCategory.AccessPoint, $"{net}.20", "Geral");
            if (s.Hq) Add("SRV-ERP", DeviceCategory.Server, $"{net}.10", "TI", true);
        }
    }

    private static string Short(string city) =>
        new string(city.Split(' ').Select(w => char.ToUpperInvariant(w[0])).ToArray()) is { Length: >= 2 } a
            ? a : city[..3].ToUpperInvariant();
}

/// <summary>
/// Modo demonstração: simula quedas e voltas para mostrar o painel em tempo real
/// sem precisar de agente nem de equipamentos reais.
/// </summary>
public sealed class DemoSimulator(IServiceScopeFactory scopes, IConfiguration config, ILogger<DemoSimulator> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.GetValue<bool>("Demo:Enabled")) return;
        await Task.Delay(TimeSpan.FromSeconds(3), ct);
        var rnd = new Random();
        await ApplyInitialScenarioAsync(ct);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(config.GetValue("Demo:IntervalSeconds", 12)));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try { await TickAsync(rnd, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Falha na simulação"); }
        }
    }

    /// <summary>Um cenário inicial realista para a primeira impressão do painel.</summary>
    private async Task ApplyInitialScenarioAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var tenantId = (await db.Tenants.OrderBy(t => t.CreatedAt).FirstAsync(ct)).Id;
        var devices = await db.Devices.Include(d => d.Site).Where(d => d.TenantId == tenantId).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var readings = new List<DeviceReading>();

        void Set(Func<Device, bool> pick, DeviceStatus status, string reason, int minutesAgo, DeviceDetails? det = null,
            double? latency = null, double? loss = null)
        {
            var d = devices.FirstOrDefault(pick);
            if (d is not null) readings.Add(new DeviceReading(d.Id, status, reason, latency, loss, now.AddMinutes(-minutesAgo), det));
        }

        Set(d => d.Site!.City == "Teresina" && d.Category == DeviceCategory.Link, DeviceStatus.Down, "Sem resposta ao ping", 7);
        foreach (var d in devices.Where(d => d.Site!.City == "Teresina" && d.Category != DeviceCategory.Link))
            readings.Add(new DeviceReading(d.Id, DeviceStatus.Down, "Sem resposta ao ping", null, null, now.AddMinutes(-7), null));
        Set(d => d.Site!.City == "Recife" && d.Category == DeviceCategory.Printer, DeviceStatus.Degraded, "Sem papel", 14,
            new DeviceDetails(["Sem papel"], [new SupplyLevel("Toner preto", 62)]));
        Set(d => d.Site!.City == "Natal" && d.Category == DeviceCategory.Printer && d.Sector == "Recepção", DeviceStatus.Down,
            "Sem resposta (ping e porta 9100)", 23,
            new DeviceDetails(PortDiagnosis: "Porta Gi1/0/11 do switch SW-NAT-01 sem link → equipamento desligado ou cabo desconectado"));
        Set(d => d.Site!.City == "Salvador" && d.Category == DeviceCategory.Link, DeviceStatus.Degraded,
            "Perda de 25% · latência média 340 ms", 4, null, 340, 25);
        Set(d => d.Site!.City == "Maceió" && d.Category == DeviceCategory.IpPhone, DeviceStatus.Down, "Sem resposta (ping e porta 5060)", 41,
            new DeviceDetails(PortDiagnosis: "Porta 7 do switch SW-MAC-01 ativa, mas o equipamento não responde → provável travamento ou IP alterado"));

        await scope.ServiceProvider.GetRequiredService<IngestionService>().IngestAsync(tenantId, readings, ct);
    }

    private async Task TickAsync(Random rnd, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var tenantId = (await db.Tenants.OrderBy(t => t.CreatedAt).FirstAsync(ct)).Id;
        var devices = await db.Devices.Include(d => d.State).Include(d => d.Site)
            .Where(d => d.TenantId == tenantId && d.Enabled).ToListAsync(ct);
        if (devices.Count == 0) return;

        var now = DateTimeOffset.UtcNow;
        var readings = new List<DeviceReading>();
        var problems = devices.Where(d => d.State?.Status is DeviceStatus.Down or DeviceStatus.Degraded).ToList();

        // Às vezes resolve um problema (inclusive um link inteiro), às vezes cria outro.
        if (problems.Count > 0 && (problems.Count > 6 || rnd.NextDouble() < 0.45))
        {
            var fix = problems[rnd.Next(problems.Count)];
            var siteDevices = fix.Site!.GatewayDeviceId == fix.Id
                ? devices.Where(d => d.SiteId == fix.SiteId && d.State?.Status != DeviceStatus.Up).ToList()
                : [fix];
            readings.AddRange(siteDevices.Select(d => new DeviceReading(d.Id, DeviceStatus.Up, null,
                Math.Round(5 + rnd.NextDouble() * 30, 1), 0, now, null)));
        }
        else
        {
            var candidates = devices.Where(d => d.State?.Status == DeviceStatus.Up && !d.Site!.IsHeadquarters).ToList();
            if (candidates.Count == 0) return;
            var d = candidates[rnd.Next(candidates.Count)];
            if (d.Category == DeviceCategory.Printer && rnd.NextDouble() < 0.6)
            {
                var alerts = new[] { "Sem papel", "Papel atolado", "Tampa aberta", "Sem toner" };
                var a = alerts[rnd.Next(alerts.Length)];
                readings.Add(new DeviceReading(d.Id, DeviceStatus.Degraded, a, d.State?.LatencyMs, 0, now,
                    new DeviceDetails([a], [new SupplyLevel("Toner preto", a == "Sem toner" ? 0 : rnd.Next(15, 90))])));
            }
            else
            {
                readings.Add(new DeviceReading(d.Id, DeviceStatus.Down,
                    d.TcpPort is { } p ? $"Sem resposta (ping e porta {p})" : "Sem resposta ao ping", null, null, now, null));
            }
        }

        await scope.ServiceProvider.GetRequiredService<IngestionService>().IngestAsync(tenantId, readings, ct);
    }
}

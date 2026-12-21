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
                // SLA da demonstração: só junto com um conjunto de demonstração recém-criado (nunca em cima de dados
                // existentes, mesmo que a empresa ainda não tenha incidentes).
                await DemoData.SeedSlaAsync(db, tenant.Id, DateTimeOffset.UtcNow);
                log.LogInformation("Dados de demonstração do SLA criados.");
            }
        }
    }
}

public static class DemoData
{
    /// <summary>Filial cujo link principal fica quase cheio na demonstração (aviso e barra vermelha).</summary>
    public const string FullLinkCity = "Recife";

    /// <summary>Uso típico do link ao longo do dia (0–1): baixo de madrugada, picos às 10h30 e às 15h.</summary>
    public static double DailyUsage(DateTimeOffset utc)
    {
        var h = utc.ToOffset(TimeSpan.FromHours(-3)).TimeOfDay.TotalHours;
        var v = 0.08 + 0.55 * Math.Exp(-Math.Pow(h - 10.5, 2) / 5) + 0.5 * Math.Exp(-Math.Pow(h - 15, 2) / 4);
        return Math.Min(0.85, v);
    }

    /// <summary>Tráfego simulado de um link (Mb/s): o link principal de <see cref="FullLinkCity"/> fica em ~94%.</summary>
    public static (double In, double Out) DemoTraffic(Device link, DateTimeOffset at, Random rnd)
    {
        var bw = link.BandwidthMbps ?? 100;
        var full = link.LinkRole == LinkRole.Primary && link.Site?.City == FullLinkCity;
        var u = link.LinkRole == LinkRole.Backup ? 0.03 : full ? 0.92 + rnd.NextDouble() * 0.05 : DailyUsage(at) * (0.8 + rnd.NextDouble() * 0.3);
        var inMbps = Math.Round(bw * Math.Min(0.99, u), 1);
        return (inMbps, Math.Round(inMbps * (0.2 + rnd.NextDouble() * 0.1), 1));
    }

    /// <summary>Histórico de 24 h do gráfico de tráfego (só se ainda não há nenhum).</summary>
    public static async Task SeedTrafficHistoryAsync(AppDb db, Guid tenantId, DateTimeOffset now, CancellationToken ct)
    {
        if (await db.LinkTrafficSamples.AnyAsync(x => x.TenantId == tenantId, ct)) return;
        var rnd = new Random(7);
        var links = await db.Devices.Include(d => d.Site).Where(d => d.TenantId == tenantId && d.IsLink && d.TrafficInterface != null).ToListAsync(ct);
        var start = LinkTrafficRecorder.BucketOf(now.AddHours(-24));
        foreach (var l in links)
            for (var b = start; b < now.AddMinutes(-5); b += TrafficRules.BucketSize)
            {
                var full = l.LinkRole == LinkRole.Primary && l.Site?.City == FullLinkCity;
                // A filial "cheia" só lota no horário comercial do histórico; agora está cheia.
                var (i, o) = full && DailyUsage(b) < 0.5 ? (Math.Round((l.BandwidthMbps ?? 100) * DailyUsage(b), 1), 5.0) : DemoTraffic(l, b, rnd);
                db.LinkTrafficSamples.Add(new LinkTrafficSample
                {
                    TenantId = tenantId, DeviceId = l.Id, BucketStart = b, InAvg = i, OutAvg = o,
                    InMax = Math.Round(Math.Min((l.BandwidthMbps ?? 100) * 0.99, i * 1.15), 1), OutMax = Math.Round(o * 1.2, 1), Samples = 5,
                });
            }
        await db.SaveChangesAsync(ct);
    }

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
        ("Filial Fortaleza Aldeota", "Fortaleza", "CE", -3.7372, -38.4997, false),
        ("Filial Fortaleza Messejana", "Fortaleza", "CE", -3.8317, -38.492, false),
        ("Filial Caucaia", "Caucaia", "CE", -3.7361, -38.6531, false),
        ("Filial Maracanaú", "Maracanaú", "CE", -3.877, -38.6256, false),
        ("Filial Sobral", "Sobral", "CE", -3.688, -40.3497, false),
        ("Filial Crato", "Crato", "CE", -7.2342, -39.4094, false),
        ("Filial Iguatu", "Iguatu", "CE", -6.3611, -39.2989, false),
        ("Filial Mossoró", "Mossoró", "RN", -5.1878, -37.3442, false),
        ("Filial Parnamirim", "Parnamirim", "RN", -5.9156, -35.2628, false),
        ("Filial Caicó", "Caicó", "RN", -6.4594, -37.0975, false),
        ("Filial Patos", "Patos", "PB", -7.0244, -37.28, false),
        ("Filial Sousa", "Sousa", "PB", -6.7592, -38.2311, false),
        ("Filial Bayeux", "Bayeux", "PB", -7.1253, -34.9322, false),
        ("Filial Olinda", "Olinda", "PE", -8.0089, -34.8553, false),
        ("Filial Jaboatão", "Jaboatão dos Guararapes", "PE", -8.113, -35.015, false),
        ("Filial Caruaru", "Caruaru", "PE", -8.2828, -35.9761, false),
        ("Filial Garanhuns", "Garanhuns", "PE", -8.8828, -36.4969, false),
        ("Filial Paulista", "Paulista", "PE", -7.9408, -34.8731, false),
        ("Filial Arapiraca", "Arapiraca", "AL", -9.7525, -36.6611, false),
        ("Filial Palmeira dos Índios", "Palmeira dos Índios", "AL", -9.4072, -36.6283, false),
        ("Filial Lagarto", "Lagarto", "SE", -10.9172, -37.6503, false),
        ("Filial Itabaiana", "Itabaiana", "SE", -10.685, -37.4253, false),
        ("Filial Feira de Santana", "Feira de Santana", "BA", -12.2664, -38.9663, false),
        ("Filial Vitória da Conquista", "Vitória da Conquista", "BA", -14.8619, -40.8444, false),
        ("Filial Camaçari", "Camaçari", "BA", -12.6996, -38.3263, false),
        ("Filial Ilhéus", "Ilhéus", "BA", -14.7936, -39.0464, false),
        ("Filial Itabuna", "Itabuna", "BA", -14.7856, -39.2803, false),
        ("Filial Barreiras", "Barreiras", "BA", -12.1528, -44.99, false),
        ("Filial Juazeiro", "Juazeiro", "BA", -9.4111, -40.4986, false),
        ("Filial Lauro de Freitas", "Lauro de Freitas", "BA", -12.8944, -38.3272, false),
        ("Filial Parnaíba", "Parnaíba", "PI", -2.9047, -41.7767, false),
        ("Filial Picos", "Picos", "PI", -7.0769, -41.4669, false),
        ("Filial Floriano", "Floriano", "PI", -6.7669, -43.0228, false),
        ("Filial Imperatriz", "Imperatriz", "MA", -5.5264, -47.4919, false),
        ("Filial Caxias", "Caxias", "MA", -4.8589, -43.3561, false),
        ("Filial Timon", "Timon", "MA", -5.0942, -42.8369, false),
        ("Filial Bacabal", "Bacabal", "MA", -4.225, -44.78, false),
        ("Filial Codó", "Codó", "MA", -4.4553, -43.8856, false),
        ("Filial Santa Inês", "Santa Inês", "MA", -3.6667, -45.38, false),
        ("Filial Balsas", "Balsas", "MA", -7.5325, -46.0356, false),
        ("Filial Fortaleza Benfica", "Fortaleza", "CE", -3.7425, -38.5381, false),
        ("Filial Aracaju Jardins", "Aracaju", "SE", -10.9425, -37.0606, false),
    ];

    private static readonly string[] Sectors = ["Financeiro", "Recepção", "Comercial", "RH", "Estoque", "Diretoria"];

    /// <summary>Filiais da demonstração com link principal e backup.</summary>
    private static readonly string[] TwoLinkCities = ["Recife", BackupScenarioCity];

    /// <summary>Filial em que o simulador deixa o link principal fora: o painel mostra "Funcionando no backup (...)".</summary>
    public const string BackupScenarioCity = "João Pessoa";

    public static void Seed(AppDb db, Guid tenantId)
    {
        var now = DateTimeOffset.UtcNow;
        var rnd = new Random(42);
        var octet = 0;
        // Operadoras fictícias (contato e contrato de exemplo; telefones e e-mails não existem).
        LinkProvider Provider(string name, string phone, string email, string contract, double hours)
        {
            var p = new LinkProvider
            {
                TenantId = tenantId, Name = name, SupportPhone = phone, SupportEmail = email, ContractNumber = contract,
                ContractRepairHours = hours, Notes = "Operadora de demonstração.",
            };
            db.LinkProviders.Add(p);
            return p;
        }
        LinkProvider[] providers =
        [
            Provider("Operadora Alfa", "(11) 0000-0001", "suporte@alfa.example.com", "ALFA-2026-001", 4),
            Provider("Operadora Beta", "(11) 0000-0002", "noc@beta.example.com", "BETA-77", 6),
            Provider("Operadora Gama", "(11) 0000-0003", "atendimento@gama.example.com", "GAMA-1234", 8),
        ];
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
                    // Petrolina simula uma filial sem dados (agente ainda não alcança).
                    DeviceId = d.Id, TenantId = tenantId, Status = s.City == "Petrolina" ? DeviceStatus.Unknown : DeviceStatus.Up,
                    LatencyMs = Math.Round(5 + rnd.NextDouble() * 40, 1), LossPercent = 0,
                    Since = now.AddDays(-3), LastUpdate = now,
                };
                db.Devices.Add(d);
                return d;
            }

            var net = $"10.{octet}.1";
            var twoLinks = TwoLinkCities.Contains(s.City);
            var gw = Add($"Link {(s.Hq ? "Principal" : twoLinks ? "Principal " + s.City : s.City)}", DeviceCategory.Link, $"{net}.1", null, true);
            gw.IsLink = true;
            gw.LinkRole = LinkRole.Primary;
            gw.LinkProviderId = providers[(octet - 1) % providers.Length].Id;
            gw.CircuitId = $"CIRC-{octet:000}-P";
            gw.BandwidthMbps = s.Hq ? 500 : 100;
            if (twoLinks)
            {
                var bk = Add($"Link Backup {s.City}", DeviceCategory.Link, $"{net}.6", null, true);
                bk.IsLink = true;
                bk.LinkRole = LinkRole.Backup;
                bk.LinkProviderId = providers[octet % providers.Length].Id; // outra operadora
                bk.CircuitId = $"CIRC-{octet:000}-B";
                bk.BandwidthMbps = 50;
            }
            var fw = Add($"FW-{Short(s.City)}", DeviceCategory.Firewall, $"{net}.2", "TI", true);
            // Velocidade dos links: tráfego lido na porta do firewall ligada a cada operadora.
            fw.SnmpEnabled = true;
            fw.State!.InterfacesJson = System.Text.Json.JsonSerializer.Serialize(new NetInterface[]
            {
                new(1, "wan1", "Link principal", 1000, true), new(2, "wan2", twoLinks ? "Link backup" : null, 1000, twoLinks),
                new(3, "internal", "LAN", 1000, true), new(4, "port4", null, 1000, false),
            }, JsonDefaults.Options);
            fw.State.InterfacesAt = now;
            gw.TrafficDeviceId = fw.Id;
            gw.TrafficInterface = "wan1";
            if (twoLinks)
            {
                var bkLink = db.Devices.Local.Last(d => d.SiteId == site.Id && d.LinkRole == LinkRole.Backup && d.IsLink);
                bkLink.TrafficDeviceId = fw.Id;
                bkLink.TrafficInterface = "wan2";
            }
            var sw = Add($"SW-{Short(s.City)}-01", DeviceCategory.Switch, $"{net}.3", "TI", true);
            if (s.Hq) Add($"SW-{Short(s.City)}-02", DeviceCategory.Switch, $"{net}.4", "TI", true);
            var small = octet > 12;
            var printers = s.Hq ? 4 : small ? 1 : 2;
            for (var i = 0; i < printers; i++)
            {
                var p = Add($"Impressora {Sectors[i % Sectors.Length]}", DeviceCategory.Printer, $"{net}.{50 + i}", Sectors[i % Sectors.Length]);
                p.UplinkSwitchId = sw.Id;
                p.UplinkPort = $"Gi1/0/{10 + i}";
            }
            var phones = s.Hq ? 8 : small ? 2 : 4;
            for (var i = 0; i < phones; i++)
                Add($"Ramal {2000 + octet * 10 + i}", DeviceCategory.IpPhone, $"{net}.{100 + i}", Sectors[i % Sectors.Length]);
            Add($"AP-{Short(s.City)}", DeviceCategory.AccessPoint, $"{net}.20", "Geral");
            if (s.Hq)
            {
                for (var i = 0; i < 4; i++) Add($"PC Escritório {i + 1}", DeviceCategory.Desktop, $"{net}.{30 + i}", "Administrativo");
            }
            else
            {
                Add("PC Gerência", DeviceCategory.Desktop, $"{net}.29", "Gerência");
                for (var i = 0; i < 2; i++) Add($"PDV {i + 1:00}", DeviceCategory.Pos, $"{net}.{30 + i}", "Caixa");
                Add("SAT Caixa 1", DeviceCategory.FiscalSat, $"{net}.35", "Caixa");
                Add("Balança Açougue", DeviceCategory.Scale, $"{net}.40", "Açougue");
                Add("Leitor Caixa 1", DeviceCategory.BarcodeReader, $"{net}.45", "Caixa");
                Add("TV Ofertas", DeviceCategory.Tv, $"{net}.48", "Filial");
            }
            // Nobreak em todas as filiais (lido por SNMP).
            var ups = Add(s.Hq ? "Nobreak CPD" : "Nobreak Rack", DeviceCategory.Ups, $"{net}.5", "TI", s.Hq);
            ups.SnmpEnabled = true; ups.SnmpCommunity = "public";
            if (s.Hq)
            {
                Add("Storage Backup", DeviceCategory.Storage, $"{net}.14", "TI");
                Add("PABX", DeviceCategory.Pbx, $"{net}.15", "TI", true);
                Add("NVR Câmeras", DeviceCategory.Recorder, $"{net}.16", "Segurança");
                Add("Relógio de Ponto", DeviceCategory.TimeClock, $"{net}.17", "RH");
                Add("Catraca Entrada", DeviceCategory.AccessControl, $"{net}.18", "Portaria");
                var sensor = Add("Sensor Temperatura CPD", DeviceCategory.TemperatureSensor, $"{net}.19", "TI", true);
                sensor.SnmpEnabled = true; sensor.SnmpCommunity = "public";
                sensor.SensorOid = "1.3.6.1.4.1.318.1.1.10.2.3.2.1.4.1";
                Add("Rádio Enlace Galpão", DeviceCategory.Radio, $"{net}.21", "TI");
            }
            if (s.Hq)
            {
                // Servidores da matriz com serviços e leitura de recursos (demonstração).
                void Server(string name, string ip, bool critical, params (string Name, int Port)[] services)
                {
                    var d = Add(name, DeviceCategory.Server, ip, "TI", critical);
                    d.MonitorResources = true;
                    d.SnmpEnabled = true;
                    d.SnmpCommunity = "public";
                    var o = 0;
                    foreach (var (n, p) in services)
                        d.Services.Add(new DeviceService { TenantId = tenantId, DeviceId = d.Id, Name = n, Port = p, Order = o++ });
                }
                Server("SRV-ERP", $"{net}.10", true, ("ERP", 8080), ("SQL Server", 1433), ("Área de trabalho remota (RDP)", 3389));
                Server("SRV-AD01", $"{net}.11", true, ("Active Directory (LDAP)", 389), ("DNS", 53));
                Server("SRV-ARQUIVOS", $"{net}.12", false, ("Compartilhamento de arquivos (SMB)", 445));
                Server("SRV-WEB", $"{net}.13", false, ("Web (HTTPS)", 443), ("Web (HTTP)", 80));
            }
        }
    }

    /// <summary>Hash que nunca bate com uma chave real: o agente de demonstração não autentica ninguém.</summary>
    public const string DemoAgentKeyHash = "demo-agent-no-key";

    /// <summary>
    /// SLA da demonstração (só em Demo:Enabled, logo depois de <see cref="Seed"/> num banco vazio): medição iniciada há ~3 meses, incidentes históricos (no prazo e fora, TI e Operadora), quedas
    /// de link correspondentes, alguns incidentes abertos e um agente "visto" (o simulador mantém o sinal fresco).
    /// </summary>
    public static async Task SeedSlaAsync(AppDb db, Guid tenantId, DateTimeOffset now)
    {
        var rnd = new Random(7);
        var sites = await db.Sites.Where(s => s.TenantId == tenantId).OrderBy(s => s.Name).ToListAsync();
        var devices = await db.Devices.Where(d => d.TenantId == tenantId).ToListAsync();
        if (sites.Count == 0) return;

        var since = now.AddMonths(-3).AddDays(-1);
        var settings = await db.SlaSettings.FirstOrDefaultAsync(s => s.TenantId == tenantId);
        if (settings is null) db.SlaSettings.Add(settings = new SlaSettings { TenantId = tenantId });
        settings.MeasuredSince = since;
        settings.ShowOnTv = false;
        // Monitoramento "desde" o início da medição: a disponibilidade só conta a partir da primeira evidência.
        foreach (var st in await db.DeviceStates.Where(x => x.TenantId == tenantId && x.Since > since).ToListAsync())
            st.Since = since;
        var calendar = settings.ToCalendar().Serialize();

        if (!await db.Agents.AnyAsync(a => a.TenantId == tenantId))
            db.Agents.Add(new Agent
            {
                TenantId = tenantId, Name = "Agente de demonstração", KeyHash = DemoAgentKeyHash, KeyPrefix = "demo",
                LastSeen = now, Version = "demo", MarkedOffline = false,
            });

        int Target(SlaLevel l) => SlaRules.TargetFor(l, settings.CriticalMinutes, settings.HighMinutes, settings.WarningMinutes);
        var siteById = sites.ToDictionary(s => s.Id);
        var linkDevices = sites.SelectMany(s => devices.Where(d => d.IsLink && d.SiteId == s.Id)).ToList(); // na ordem das filiais
        var others = devices.Where(d => siteById.ContainsKey(d.SiteId) && !d.IsLink).ToList();
        var historyDays = (now - since).TotalDays - 2;

        for (var n = 0; n < 62; n++)
        {
            var start = now.AddDays(-2 - rnd.NextDouble() * historyDays).AddMinutes(-rnd.Next(0, 600));
            // Os meses mais antigos tiveram mais atrasos: o gráfico mostra a TI melhorando.
            var age = (now - start).TotalDays / historyDays;
            var late = rnd.NextDouble() < 0.10 + 0.30 * age;
            var isLink = rnd.NextDouble() < 0.30;
            Device d; Site site; SlaLevel level; var cause = SlaCause.Ti;
            if (isLink)
            {
                d = linkDevices[rnd.Next(linkDevices.Count)];
                site = siteById[d.SiteId];
                // Principal fora = Crítico; backup fora (com o principal no ar) = Alto.
                level = SlaRules.LinkLevel(d.LinkRole == LinkRole.Primary, anotherLinkUp: true); cause = SlaCause.Operadora;
            }
            else
            {
                d = others[rnd.Next(others.Count)];
                site = siteById[d.SiteId];
                level = d.IsCritical ? SlaLevel.Critical
                    : d.Category == DeviceCategory.Printer && rnd.NextDouble() < 0.5 ? SlaLevel.Warning : SlaLevel.High;
            }
            var target = Target(level);
            var minutes = late ? target * (1.2 + rnd.NextDouble() * 1.8) : target * (0.1 + rnd.NextDouble() * 0.85);
            var end = start.AddMinutes(Math.Round(minutes));
            db.SlaIncidents.Add(new SlaIncident
            {
                TenantId = tenantId, DeviceId = d.Id, SiteId = site.Id, DeviceName = d.Name, Level = level, Cause = cause,
                StartedAt = start, EndedAt = end, TargetMinutes = target, Calendar = calendar, State = SlaIncidentState.Resolved,
                LinkProviderId = isLink ? d.LinkProviderId : null, CircuitId = isLink ? d.CircuitId : null,
                LinkRole = isLink ? d.LinkRole : null,
            });
            // Queda do link correspondente: alimenta a disponibilidade das filiais e das operadoras.
            if (isLink)
                db.Outages.Add(new Outage
                {
                    TenantId = tenantId, DeviceId = d.Id, SiteId = site.Id, Status = DeviceStatus.Down,
                    Reason = "Sem resposta ao ping", StartedAt = start, EndedAt = end,
                });
        }

        // Abertos agora: equipamentos que o simulador derruba na partida (SRV-WEB, telefone de Maceió). O servidor nunca é
        // "consertado" pelo simulador, então o incidente perto do prazo (Alto = 8 h, aberto há 7 h) continua na tela.
        void Open(Func<Device, bool> pick, SlaLevel level, TimeSpan ago)
        {
            var d = devices.FirstOrDefault(pick);
            if (d is null) return;
            db.SlaIncidents.Add(new SlaIncident
            {
                TenantId = tenantId, DeviceId = d.Id, SiteId = d.SiteId, DeviceName = d.Name, Level = level,
                Cause = SlaCause.Ti, StartedAt = now - ago, TargetMinutes = Target(level), Calendar = calendar,
                State = SlaIncidentState.Open,
            });
        }
        Open(d => d.Name == "SRV-WEB", SlaLevel.High, TimeSpan.FromHours(7));
        Open(d => siteById[d.SiteId].City == "Maceió" && d.Category == DeviceCategory.IpPhone, SlaLevel.High, TimeSpan.FromMinutes(95));

        await db.SaveChangesAsync();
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

    /// <summary>
    /// Mantém o agente de demonstração "visto" (sem ele a disponibilidade do SLA aparece como "—"). O vigia não roda
    /// em modo demonstração, então nunca marca esse agente como offline nem abre intervalos sem monitoramento.
    /// </summary>
    private static Task<int> RefreshDemoAgentAsync(AppDb db, Guid tenantId, CancellationToken ct) =>
        db.Agents.Where(a => a.TenantId == tenantId && a.KeyHash == DemoData.DemoAgentKeyHash)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.LastSeen, DateTimeOffset.UtcNow).SetProperty(a => a.MarkedOffline, false), ct);

    /// <summary>Um cenário inicial realista para a primeira impressão do painel.</summary>
    private async Task ApplyInitialScenarioAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var tenantId = (await db.Tenants.OrderBy(t => t.CreatedAt).FirstAsync(ct)).Id;
        await RefreshDemoAgentAsync(db, tenantId, ct);
        var devices = await db.Devices.Include(d => d.Site).Where(d => d.TenantId == tenantId).ToListAsync(ct);
        await DemoData.SeedTrafficHistoryAsync(db, tenantId, DateTimeOffset.UtcNow, ct);
        await DemoWifi.SeedAsync(db, tenantId, DateTimeOffset.UtcNow, ct);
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
        // Filial com principal e backup: o principal cai e ela segue no backup ("Funcionando no backup (operadora)").
        Set(d => d.Site!.City == DemoData.BackupScenarioCity && d.IsLink && d.LinkRole == LinkRole.Primary, DeviceStatus.Down,
            "Sem resposta ao ping", 18);
        Set(d => d.Site!.City == "Recife" && d.Category == DeviceCategory.Printer, DeviceStatus.Degraded, "Sem papel", 14,
            new DeviceDetails(["Sem papel"], [new SupplyLevel("Toner preto", 62)]));
        Set(d => d.Site!.City == "Natal" && d.Category == DeviceCategory.Printer && d.Sector == "Recepção", DeviceStatus.Down,
            "Sem resposta (ping e porta 9100)", 23,
            new DeviceDetails(PortDiagnosis: "Porta Gi1/0/11 do switch SW-NAT-01 sem link → equipamento desligado ou cabo desconectado"));
        Set(d => d.Site!.City == "Salvador" && d.Category == DeviceCategory.Link, DeviceStatus.Degraded,
            "Perda de 25% · latência média 340 ms", 4, null, 340, 25);
        Set(d => d.Site!.City == "Maceió" && d.Category == DeviceCategory.IpPhone, DeviceStatus.Down, "Sem resposta (ping e porta 5060)", 41,
            new DeviceDetails(PortDiagnosis: "Porta 7 do switch SW-MAC-01 ativa, mas o equipamento não responde → provável travamento ou IP alterado"));

        // Nobreak na bateria numa filial e CPD esquentando (demonstração).
        Set(d => d.Site!.City == "Caruaru" && d.Category == DeviceCategory.Ups, DeviceStatus.Down,
            "Nobreak na bateria (queda de energia) · 78% · 23 min", 6,
            new DeviceDetails(Power: new PowerStatus(true, "Normal", 78, 23, 360)));
        Set(d => d.Category == DeviceCategory.TemperatureSensor, DeviceStatus.Degraded, "Temperatura 33,5 °C (atenção ≥ 32 °C)", 12,
            new DeviceDetails(TemperatureC: 33.5));
        foreach (var u in devices.Where(d => d.Category == DeviceCategory.Ups && d.Site!.City != "Caruaru").Take(60))
            readings.Add(new DeviceReading(u.Id, DeviceStatus.Up, null, 3, 0, now.AddDays(-3),
                new DeviceDetails(Power: new PowerStatus(false, "Normal", 100, 45, 0))));

        // Servidores: leituras de serviços e recursos para a demonstração.
        var at = now;
        ServiceStatus Svc(string n, int p, bool up = true, double ms = 2) => new(n, p, up, up ? ms : null);
        DiskUsage Disk(string n, double pct, double gb) => new(n, pct, gb);
        Set(d => d.Name == "SRV-ERP", DeviceStatus.Up, "", 0,
            new DeviceDetails(Services: [Svc("ERP", 8080, ms: 4), Svc("SQL Server", 1433, ms: 1), Svc("Área de trabalho remota (RDP)", 3389)],
                Resources: new ResourceUsage(37, 71, [Disk("C:", 58, 256), Disk("D:", 64, 1024)], at)), 3, 0);
        Set(d => d.Name == "SRV-AD01", DeviceStatus.Up, "", 0,
            new DeviceDetails(Services: [Svc("Active Directory (LDAP)", 389), Svc("DNS", 53, ms: 1)],
                Resources: new ResourceUsage(12, 54, [Disk("C:", 41, 128)], at)), 2, 0);
        Set(d => d.Name == "SRV-ARQUIVOS", DeviceStatus.Degraded, "Disco E: 93%", 26,
            new DeviceDetails(Services: [Svc("Compartilhamento de arquivos (SMB)", 445, ms: 3)],
                Resources: new ResourceUsage(18, 62, [Disk("C:", 49, 128), Disk("E:", 93, 4000)], at)), 3, 0);
        Set(d => d.Name == "SRV-WEB", DeviceStatus.Down, "Serviço Web (HTTPS) (porta 443) não responde", 9,
            new DeviceDetails(Services: [Svc("Web (HTTPS)", 443, up: false), Svc("Web (HTTP)", 80, ms: 2)],
                Resources: new ResourceUsage(8, 33, [Disk("/", 22, 80)], at)), 2, 0);

        await scope.ServiceProvider.GetRequiredService<IngestionService>().IngestAsync(tenantId, readings, ct);
    }

    private async Task TickAsync(Random rnd, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var tenantId = (await db.Tenants.OrderBy(t => t.CreatedAt).FirstAsync(ct)).Id;
        await RefreshDemoAgentAsync(db, tenantId, ct);
        var devices = await db.Devices.Include(d => d.State).Include(d => d.Site)
            .Where(d => d.TenantId == tenantId && d.Enabled).ToListAsync(ct);
        if (devices.Count == 0) return;

        var now = DateTimeOffset.UtcNow;
        var readings = new List<DeviceReading>();
        // O link principal da filial "no backup" não é consertado sozinho: o cenário fica sempre visível na demonstração
        // (só volta se outra queda derrubar a filial inteira e ela for consertada junto).
        var problems = devices.Where(d => d.State?.Status is DeviceStatus.Down or DeviceStatus.Degraded
            && d.Category is not (DeviceCategory.Server or DeviceCategory.Ups or DeviceCategory.TemperatureSensor)
            && !(d.IsLink && d.LinkRole == LinkRole.Primary && d.Site!.City == DemoData.BackupScenarioCity)).ToList();

        // Às vezes resolve um problema (inclusive um link inteiro), às vezes cria outro.
        if (problems.Count > 0 && (problems.Count > 6 || rnd.NextDouble() < 0.45))
        {
            var fix = problems[rnd.Next(problems.Count)];
            var siteDevices = fix.IsLink
                ? devices.Where(d => d.SiteId == fix.SiteId && d.State?.Status != DeviceStatus.Up).ToList()
                : [fix];
            readings.AddRange(siteDevices.Select(d => new DeviceReading(d.Id, DeviceStatus.Up, null,
                Math.Round(5 + rnd.NextDouble() * 30, 1), 0, now, null)));
        }
        else
        {
            var candidates = devices.Where(d => d.State?.Status == DeviceStatus.Up && !d.Site!.IsHeadquarters && d.Category is not (DeviceCategory.Ups or DeviceCategory.TemperatureSensor)).ToList();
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

        // Velocidade dos links: uma medição por minuto para cada link no ar.
        if (now - _lastTraffic >= TimeSpan.FromSeconds(55))
        {
            _lastTraffic = now;
            foreach (var l in devices.Where(d => d.IsLink && d.TrafficInterface != null
                         && d.State?.Status is DeviceStatus.Up or DeviceStatus.Degraded && readings.All(r => r.DeviceId != d.Id)))
            {
                var (i, o) = DemoData.DemoTraffic(l, now, rnd);
                readings.Add(new DeviceReading(l.Id, l.State!.Status, l.State.Reason, l.State.LatencyMs, l.State.LossPercent, l.State.Since,
                    new DeviceDetails(Traffic: new LinkTraffic(i, o, 1000, l.TrafficInterface, now))));
            }
        }

        await scope.ServiceProvider.GetRequiredService<IngestionService>().IngestAsync(tenantId, readings, ct);

        // Antenas: leitura simulada do ExtremeCloud IQ a cada 5 minutos.
        if (now - _lastWifi >= WifiRules.PollInterval)
        {
            _lastWifi = now;
            await DemoWifi.TickAsync(db, scope.ServiceProvider.GetRequiredService<WifiSync>(), tenantId, now, rnd, ct);
        }
    }

    private DateTimeOffset _lastTraffic = DateTimeOffset.MinValue;
    private DateTimeOffset _lastWifi = DateTimeOffset.MinValue;
}

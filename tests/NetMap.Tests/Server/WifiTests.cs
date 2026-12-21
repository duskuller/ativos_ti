using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Endpoints;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

/// <summary>Antenas (ExtremeCloud IQ): leitura da API, ligação com os equipamentos, histórico e painel.</summary>
public class WifiTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private sealed class FakeXiq : IXiqClient
    {
        public IReadOnlyList<XiqAp> Aps { get; set; } = [];
        public string? Error { get; set; }
        public string? LastToken { get; private set; }
        public Task<IReadOnlyList<XiqAp>> ListApsAsync(string baseUrl, string token, CancellationToken ct)
        {
            LastToken = token;
            if (Error is not null) throw new XiqException(Error);
            return Task.FromResult(Aps);
        }
    }

    private static Device Dev(string name, string ip, DeviceCategory cat = DeviceCategory.AccessPoint, string? serial = null) =>
        new() { Name = name, Ip = ip, Category = cat, SerialNumber = serial };

    [Fact]
    public void Le_pagina_de_equipamentos_so_com_antenas()
    {
        var json = JsonNode.Parse("""
            {"page":1,"count":3,"total_pages":2,"total_count":4,"data":[
              {"id":101,"hostname":"AP-SALAO","ip_address":"10.1.0.10","serial_number":"S1","connected":true,"device_function":"AP","active_clients":23,"product_type":"AP_305C"},
              {"id":102,"hostname":"SW-01","ip_address":"10.1.0.2","device_function":"SWITCH"},
              {"id":"103","hostname":"AP-ESTOQUE","connected":false,"product_type":"AP_410C"}
            ]}
            """)!;
        var (items, pages) = XiqClient.ParseDevices(json);
        Assert.Equal(2, pages);
        Assert.Equal(2, items.Count);
        Assert.Equal(new XiqAp("101", "AP-SALAO", "10.1.0.10", "S1", null, true, 23, "AP_305C"), items[0]);
        Assert.Equal("103", items[1].Id);
        Assert.False(items[1].Connected);
        Assert.Null(items[1].Clients);
    }

    [Fact]
    public void Conta_clientes_ativos_por_antena()
    {
        var counts = new Dictionary<string, int>();
        var pages = XiqClient.CountClients(JsonNode.Parse("""{"total_pages":3,"data":[{"device_id":101},{"device_id":101},{"device_id":103},{"id":9}]}""")!, counts);
        Assert.Equal(3, pages);
        Assert.Equal(2, counts["101"]);
        Assert.Equal(1, counts["103"]);
    }

    [Fact]
    public void Endereco_da_api_precisa_ser_https()
    {
        Assert.Equal("https://api.extremecloudiq.com/", XiqClient.BaseUri("https://api.extremecloudiq.com").ToString());
        Assert.Throws<XiqException>(() => XiqClient.BaseUri("http://api.extremecloudiq.com"));
        Assert.Throws<XiqException>(() => XiqClient.BaseUri("nada"));
    }

    [Fact]
    public void Liga_antena_por_serie_depois_ip_depois_nome()
    {
        var bySerial = Dev("Antena do caixa", "10.1.0.50", serial: "ABC123");
        var byIp = Dev("Qualquer", "10.1.0.11");
        var byName = Dev("ap-estoque", "10.1.0.99");
        var other = Dev("AP-SALAO", "10.1.0.77", DeviceCategory.Other);
        var aps = new List<XiqAp>
        {
            new("1", "AP-CAIXA", "10.9.9.9", "abc123", null, true, 5, null),
            new("2", "AP-X", "10.1.0.11", null, null, true, 3, null),
            new("3", "AP-ESTOQUE.empresa.local", null, null, null, true, 1, null),
            new("4", "AP-NOVA", "10.1.0.200", null, null, true, 1, null),
        };
        var m = WifiSync.Match(aps, [other, byName, byIp, bySerial]);
        Assert.Same(bySerial, m["1"]);
        Assert.Same(byIp, m["2"]);
        Assert.Same(byName, m["3"]);
        Assert.False(m.ContainsKey("4"));
    }

    [Fact]
    public void Painel_conta_aparelhos_e_lista_antenas_cheias()
    {
        var now = DateTimeOffset.UtcNow;
        Device Ap(string name, int clients, bool? connected = true, int ageMin = 1, int? full = null) => new()
        {
            Name = name, Ip = "10.0.0.1", Category = DeviceCategory.AccessPoint, WifiWarnAbove = full is null ? null : full - 10, WifiFullAbove = full,
            State = new DeviceState { WifiClients = clients, WifiAt = now.AddMinutes(-ageMin), WifiConnected = connected },
        };
        var w = DashboardBuilder.WifiOf([Ap("AP-SALAO", 47), Ap("AP-CAIXA", 12), Ap("AP-OFF", 50, false), Ap("AP-VELHA", 99, ageMin: 60),
            Ap("AP-PEQ", 12, full: 11)], now)!;
        Assert.Equal(4, w.Aps);
        Assert.Equal(71, w.Clients);
        Assert.Equal(["AP-SALAO", "AP-PEQ"], w.FullAps);
        Assert.Null(DashboardBuilder.WifiOf([new Device { Name = "x", Ip = "1" }], now));
    }

    [Fact]
    public void Planta_aceita_png_e_recusa_outros_formatos()
    {
        var png = new byte[]
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            0, 0, 0x03, 0x20, 0, 0, 0x02, 0x58,
        };
        var (plan, err) = WifiEndpoints.BuildPlan(png, "  Térreo ", "Andar 1");
        Assert.Null(err);
        Assert.Equal(("Térreo", 800, 600, "image/png"), (plan!.Name, plan.Width, plan.Height, plan.ContentType));
        Assert.NotNull(WifiEndpoints.BuildPlan("%PDF-1.4 ..."u8.ToArray(), null, "x").Error);
        var huge = (byte[])png.Clone();
        huge[18] = 0xFF; // largura 65k
        Assert.NotNull(WifiEndpoints.BuildPlan(huge, null, "x").Error);
    }

    private async Task<(Guid Tenant, Guid Site, Guid Ap1, Guid Ap2)> SeedAsync()
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "WF " + Guid.NewGuid().ToString("N")[..6] };
        var site = new Site { TenantId = t.Id, Name = "Loja Centro" };
        var ap1 = new Device { TenantId = t.Id, SiteId = site.Id, Name = "AP-SALAO", Ip = "10.7.0.10", Category = DeviceCategory.AccessPoint };
        var ap2 = new Device { TenantId = t.Id, SiteId = site.Id, Name = "AP-CAIXA", Ip = "10.7.0.11", Category = DeviceCategory.AccessPoint };
        db.AddRange(t, site, ap1, ap2);
        db.Add(new DeviceState { DeviceId = ap1.Id, TenantId = t.Id, Status = DeviceStatus.Up, Since = DateTimeOffset.UtcNow, LastUpdate = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        return (t.Id, site.Id, ap1.Id, ap2.Id);
    }

    private static WifiSync NewSync(IServiceProvider sp, IXiqClient xiq, SecretBox box, TimeProvider? time = null) =>
        new(sp.GetRequiredService<AppDb>(), xiq, box, sp.GetRequiredService<StatusBroadcaster>(), time ?? TimeProvider.System);

    [Fact]
    public async Task Sincroniza_grava_estado_historico_e_antenas_sem_cadastro()
    {
        if (fx.Services is null) return;
        var w = await SeedAsync();
        var box = new SecretBox(new EphemeralDataProtectionProvider());
        var clock = new NetMap.Tests.Agent.ManualTime(WifiRules.BucketOf(DateTimeOffset.UtcNow).AddMinutes(1));
        var xiq = new FakeXiq
        {
            Aps =
            [
                new("1", "AP-SALAO", "10.7.0.10", null, null, true, 30, null),
                new("2", "ap-caixa", "10.99.0.1", null, null, true, 10, null),
                new("3", "AP-DEPOSITO", "10.7.0.50", null, null, true, 4, null),
            ],
        };
        using (var scope = fx.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            db.WifiSettings.Add(new WifiSettings { TenantId = w.Tenant, Enabled = true, TokenProtected = box.Protect("tok-123") });
            await db.SaveChangesAsync();
        }
        using (var scope = fx.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Use(w.Tenant);
            var r = await NewSync(scope.ServiceProvider, xiq, box, clock).SyncAsync(w.Tenant, default);
            Assert.True(r.Ok);
            Assert.Equal((3, 2, 40), (r.Found, r.Matched, r.Clients));
            Assert.Equal("tok-123", xiq.LastToken);
        }
        // Segunda leitura no mesmo bloco de 5 min: faz a média.
        xiq.Aps = [new("1", "AP-SALAO", "10.7.0.10", null, null, true, 50, null)];
        clock.Advance(TimeSpan.FromMinutes(2));
        using (var scope = fx.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Use(w.Tenant);
            await NewSync(scope.ServiceProvider, xiq, box, clock).SyncAsync(w.Tenant, default);
        }
        using (var scope = fx.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var s1 = await db.DeviceStates.FirstAsync(x => x.DeviceId == w.Ap1);
            Assert.Equal(50, s1.WifiClients);
            var s2 = await db.DeviceStates.FirstAsync(x => x.DeviceId == w.Ap2); // estado criado pela sincronização
            Assert.Equal(10, s2.WifiClients);
            Assert.Equal(DeviceStatus.Unknown, s2.Status);
            var samples = await db.WifiClientSamples.Where(x => x.DeviceId == w.Ap1).ToListAsync();
            var sample = Assert.Single(samples);
            Assert.Equal(40, sample.Clients);
            Assert.Equal(50, sample.MaxClients);
            Assert.Equal(2, sample.Samples);
            var settings = await db.WifiSettings.FirstAsync(x => x.TenantId == w.Tenant);
            Assert.Null(settings.LastError);
            Assert.Equal(1, settings.ApsFound);
        }
    }

    [Fact]
    public async Task Erro_da_api_fica_gravado_sem_apagar_a_leitura()
    {
        if (fx.Services is null) return;
        var w = await SeedAsync();
        var box = new SecretBox(new EphemeralDataProtectionProvider());
        using (var scope = fx.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            db.WifiSettings.Add(new WifiSettings { TenantId = w.Tenant, Enabled = true, TokenProtected = box.Protect("x") });
            await db.SaveChangesAsync();
        }
        using (var scope = fx.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Use(w.Tenant);
            var r = await NewSync(scope.ServiceProvider, new FakeXiq { Error = "A chave da API foi recusada" }, box).SyncAsync(w.Tenant, default);
            Assert.False(r.Ok);
            var s = await scope.ServiceProvider.GetRequiredService<AppDb>().WifiSettings.FirstAsync(x => x.TenantId == w.Tenant);
            Assert.Equal("A chave da API foi recusada", s.LastError);
            Assert.NotNull(s.LastSyncAt);
            Assert.Null(s.LastOkAt);
        }
    }

    [Fact]
    public async Task Mapa_da_filial_mostra_antenas_planta_e_nivel()
    {
        if (fx.Services is null) return;
        var w = await SeedAsync();
        using var scope = fx.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var plan = new FloorPlan { TenantId = w.Tenant, SiteId = w.Site, Name = "Térreo", Image = [1], Width = 10, Height = 10 };
        db.FloorPlans.Add(plan);
        var ap1 = await db.Devices.Include(d => d.State).FirstAsync(d => d.Id == w.Ap1);
        (ap1.FloorPlanId, ap1.PlanX, ap1.PlanY) = (plan.Id, 0.25, 0.5);
        ap1.State!.WifiClients = 45;
        ap1.State.WifiAt = DateTimeOffset.UtcNow;
        ap1.State.WifiConnected = true;
        await db.SaveChangesAsync();

        var site = await db.Sites.FirstAsync(s => s.Id == w.Site);
        var dto = await WifiEndpoints.BuildSiteAsync(db, site, DateTimeOffset.UtcNow, default);
        Assert.Single(dto.Plans);
        Assert.Equal(2, dto.Aps.Count);
        var a = dto.Aps.First(x => x.DeviceId == w.Ap1);
        Assert.Equal((plan.Id, 0.25, 0.5, 45, WifiLevel.Full), (a.FloorPlanId!.Value, a.X!.Value, a.Y!.Value, a.Clients!.Value, a.Level!.Value));
        Assert.Null(dto.Aps.First(x => x.DeviceId == w.Ap2).Clients);
        Assert.Equal(45, dto.Clients);

        // Apagar a planta tira a antena dela (posição zera).
        db.FloorPlans.Remove(plan);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var again = await db.Devices.AsNoTracking().FirstAsync(d => d.Id == w.Ap1);
        Assert.Null(again.FloorPlanId);
    }

    [Fact]
    public async Task Relatorio_de_pico_soma_antenas_e_nao_mistura_empresas()
    {
        if (fx.Services is null) return;
        var w = await SeedAsync();
        var other = await SeedAsync();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("America/Fortaleza");
        // Segunda 2026-12-14, 10h locais (13h UTC): AP1 20 + AP2 10 = 30 no mesmo bloco.
        var at = new DateTimeOffset(2026, 12, 14, 13, 0, 0, TimeSpan.Zero);
        using var scope = fx.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        db.WifiClientSamples.AddRange(
            new WifiClientSample { TenantId = w.Tenant, DeviceId = w.Ap1, BucketStart = at, Clients = 20, MaxClients = 22, Samples = 1 },
            new WifiClientSample { TenantId = w.Tenant, DeviceId = w.Ap2, BucketStart = at, Clients = 10, MaxClients = 10, Samples = 1 },
            new WifiClientSample { TenantId = w.Tenant, DeviceId = w.Ap1, BucketStart = at.AddHours(5), Clients = 4, MaxClients = 4, Samples = 1 },
            new WifiClientSample { TenantId = other.Tenant, DeviceId = other.Ap1, BucketStart = at, Clients = 500, MaxClients = 500, Samples = 1 });
        await db.SaveChangesAsync();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Use(w.Tenant);
        var r = await WifiEndpoints.BuildReportAsync(db, w.Tenant, tz, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 20), null, null, null, default);
        Assert.Equal((1, 10, 30.0), (r.Peak.PeakWeekday!.Value, r.Peak.PeakHour!.Value, r.Peak.PeakAverage!.Value));
        Assert.Equal(2, r.Aps.Count);
        var ap1 = r.Aps.First(a => a.DeviceId == w.Ap1);
        Assert.Equal((12.0, 22, 10), (ap1.Average!.Value, ap1.Max!.Value, ap1.PeakHour!.Value));
        Assert.DoesNotContain(r.Aps, a => a.DeviceId == other.Ap1);
        var none = await WifiEndpoints.BuildReportAsync(db, w.Tenant, tz, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 20), null, null, "Outra filial", default);
        Assert.Equal(0, none.Peak.Samples);
    }
}

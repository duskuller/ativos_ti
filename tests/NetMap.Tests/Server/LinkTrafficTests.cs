using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Endpoints;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

/// <summary>Velocidade dos links: medição, histórico de 5 min, aviso "link quase cheio" e painel.</summary>
public class LinkTrafficTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private sealed record World(Guid Tenant, Guid Site, string SiteName, Guid Link);

    private async Task<World> SeedAsync(int? bandwidth = 200)
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "LT " + Guid.NewGuid().ToString("N")[..6] };
        var site = new Site { TenantId = t.Id, Name = "Filial " + Guid.NewGuid().ToString("N")[..4] };
        var vivo = new LinkProvider { TenantId = t.Id, Name = "Vivo" };
        var link = new Device
        {
            TenantId = t.Id, SiteId = site.Id, Name = "Link Vivo", Ip = "10.4.0.1", Category = DeviceCategory.Link, IsLink = true,
            LinkProviderId = vivo.Id, BandwidthMbps = bandwidth, TrafficInterface = "wan1",
        };
        db.AddRange(t, site, vivo, link);
        db.Add(new NetMap.Server.Data.Agent { TenantId = t.Id, Name = "ag", KeyHash = Guid.NewGuid().ToString("N"), KeyPrefix = "x", LastSeen = DateTimeOffset.UtcNow.AddDays(1) });
        db.Add(new DeviceState { DeviceId = link.Id, TenantId = t.Id, Since = DateTimeOffset.UtcNow.AddDays(-1), LastUpdate = DateTimeOffset.UtcNow, Status = DeviceStatus.Up });
        await db.SaveChangesAsync();
        return new World(t.Id, site.Id, site.Name, link.Id);
    }

    private async Task SendAsync(World w, double inMbps, double outMbps, DateTimeOffset at)
    {
        using var scope = fx.Services!.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IngestionService>().IngestAsync(w.Tenant,
        [
            new DeviceReading(w.Link, DeviceStatus.Up, null, 5, 0, DateTimeOffset.UtcNow.AddDays(-1),
                new DeviceDetails(Traffic: new LinkTraffic(inMbps, outMbps, 1000, "wan1", at))),
        ]);
    }

    private List<NotifyEvent> Events(Guid tenant)
    {
        var q = fx.Services!.GetRequiredService<NotificationQueue>();
        var list = new List<NotifyEvent>();
        while (q.Reader.TryRead(out var e)) list.Add(e);
        return list.Where(e => e.TenantId == tenant).ToList();
    }

    private async Task<T> Db<T>(Func<AppDb, Task<T>> f)
    {
        using var scope = fx.Services!.CreateScope();
        return await f(scope.ServiceProvider.GetRequiredService<AppDb>());
    }

    [Fact]
    public async Task Grava_medicao_e_junta_no_bloco_de_5_minutos()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var bucket = LinkTrafficRecorder.BucketOf(DateTimeOffset.UtcNow.AddMinutes(-10));
        await SendAsync(w, 100, 20, bucket.AddSeconds(30));
        await SendAsync(w, 100, 20, bucket.AddSeconds(30)); // mesma medição de novo (snapshot): ignorada
        await SendAsync(w, 50, 40, bucket.AddSeconds(90));

        var st = await Db(db => db.DeviceStates.AsNoTracking().FirstAsync(s => s.DeviceId == w.Link));
        Assert.Equal(50, st.TrafficInMbps);
        Assert.Equal(40, st.TrafficOutMbps);
        var sample = Assert.Single(await Db(db => db.LinkTrafficSamples.AsNoTracking().Where(x => x.DeviceId == w.Link).ToListAsync()));
        Assert.Equal(bucket, sample.BucketStart);
        Assert.Equal(2, sample.Samples);
        Assert.Equal(75, sample.InAvg, 3);
        Assert.Equal(100, sample.InMax);
        Assert.Equal(40, sample.OutMax);
    }

    [Fact]
    public async Task Avisa_link_cheio_depois_de_10_minutos_e_quando_normaliza()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-11); // a última medição fica recente (painel mostra só até 5 min)
        Events(w.Tenant);
        await SendAsync(w, 188, 46, t0);
        await SendAsync(w, 190, 46, t0.AddMinutes(5));
        Assert.Empty(Events(w.Tenant));
        await SendAsync(w, 185, 46, t0.AddMinutes(10));
        var full = Assert.Single(Events(w.Tenant));
        Assert.Equal(NotifyKind.LinkFull, full.Kind);
        Assert.Equal(AlertLevel.Warning, full.Level);
        Assert.Equal($"Link quase cheio – {w.SiteName} (Vivo)", full.Title);
        Assert.Contains("Download 185 Mb/s (93%)", full.Detail);

        var site = await Db(db => fx.Services!.CreateScope().ServiceProvider.GetRequiredService<DashboardBuilder>().BuildAsync(w.Tenant));
        var lv = Assert.Single(Assert.Single(site.Sites).Links);
        Assert.True(lv.TrafficFull);
        Assert.Equal(93, lv.InPercent);
        Assert.Equal(200, lv.BandwidthMbps);

        await SendAsync(w, 160, 46, t0.AddMinutes(12)); // 80%: ainda cheio
        Assert.Empty(Events(w.Tenant));
        await SendAsync(w, 100, 46, t0.AddMinutes(14));
        var ok = Assert.Single(Events(w.Tenant));
        Assert.Equal(NotifyKind.LinkFullOk, ok.Kind);
        Assert.Equal($"Link normal de novo – {w.SiteName} (Vivo)", ok.Title);
        Assert.Contains("Ficou cheio por 14 min", ok.Detail);
    }

    [Fact]
    public async Task Sem_velocidade_contratada_ou_em_manutencao_nao_avisa()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(bandwidth: null);
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-20);
        Events(w.Tenant);
        for (var i = 0; i <= 12; i += 3) await SendAsync(w, 5000, 46, t0.AddMinutes(i));
        Assert.Empty(Events(w.Tenant));

        var m = await SeedAsync();
        await Db(async db =>
        {
            db.Add(new MaintenanceWindow { TenantId = m.Tenant, DeviceId = m.Link, StartsAt = t0.AddHours(-1), EndsAt = t0.AddHours(3), Reason = "Troca" });
            return await db.SaveChangesAsync();
        });
        for (var i = 0; i <= 12; i += 3) await SendAsync(m, 199, 46, t0.AddMinutes(i));
        Assert.Empty(Events(m.Tenant));
    }

    [Fact]
    public void Fonte_do_trafego_para_o_agente()
    {
        var fw = new Device { Name = "FW", Ip = "10.4.0.254", Category = DeviceCategory.Firewall, SnmpEnabled = true, SnmpCommunity = "leitura" };
        var link = new Device { Name = "Link", Ip = "200.1.1.1", IsLink = true, TrafficDeviceId = fw.Id, TrafficInterface = " wan1 " };
        var byId = new Dictionary<Guid, Device> { [fw.Id] = fw, [link.Id] = link };
        Assert.Equal(new TrafficSource("10.4.0.254", new SnmpSettings("leitura"), "wan1"), AgentEndpoints.TrafficSourceFor(link, byId));

        fw.SnmpEnabled = false; // sem SNMP no firewall: não mede
        Assert.Null(AgentEndpoints.TrafficSourceFor(link, byId));
        fw.SnmpEnabled = true;
        fw.Enabled = false;
        Assert.Null(AgentEndpoints.TrafficSourceFor(link, byId));

        var self = new Device { Name = "Link", Ip = "10.4.0.1", IsLink = true, SnmpEnabled = true, TrafficInterface = "ether1" };
        Assert.Equal("10.4.0.1", AgentEndpoints.TrafficSourceFor(self, new Dictionary<Guid, Device>())!.Host);
        self.IsLink = false;
        Assert.Null(AgentEndpoints.TrafficSourceFor(self, new Dictionary<Guid, Device>()));
    }
}

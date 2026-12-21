using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

/// <summary>Janela de manutenção (sem aviso/SLA, painel, fim da janela) e vencimento de garantias/licenças.</summary>
public class MaintenanceTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private sealed record World(Guid Tenant, Guid Site, string SiteName, Guid Link, Guid Printer);

    private async Task<World> SeedAsync()
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "MT " + Guid.NewGuid().ToString("N")[..6] };
        var site = new Site { TenantId = t.Id, Name = "Filial " + Guid.NewGuid().ToString("N")[..4] };
        var link = new Device { TenantId = t.Id, SiteId = site.Id, Name = "Link", Ip = "10.3.0.1", Category = DeviceCategory.Firewall, IsLink = true };
        var printer = new Device { TenantId = t.Id, SiteId = site.Id, Name = "Impressora", Ip = "10.3.0.10", Category = DeviceCategory.Printer };
        db.AddRange(t, site, link, printer);
        db.Add(new NetMap.Server.Data.Agent { TenantId = t.Id, Name = "ag", KeyHash = Guid.NewGuid().ToString("N"), KeyPrefix = "x", LastSeen = DateTimeOffset.UtcNow.AddDays(1) });
        foreach (var d in new[] { link, printer })
            db.Add(new DeviceState { DeviceId = d.Id, TenantId = t.Id, Since = DateTimeOffset.UtcNow.AddDays(-1), LastUpdate = DateTimeOffset.UtcNow, Status = DeviceStatus.Up });
        await db.SaveChangesAsync();
        return new World(t.Id, site.Id, site.Name, link.Id, printer.Id);
    }

    private async Task<Guid> WindowAsync(World w, Guid? site, Guid? device, DateTimeOffset start, DateTimeOffset end)
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var mw = new MaintenanceWindow { TenantId = w.Tenant, SiteId = site, DeviceId = device, StartsAt = start, EndsAt = end, Reason = "Troca do rack" };
        db.Add(mw);
        await db.SaveChangesAsync();
        return mw.Id;
    }

    private async Task IngestAsync(Guid tenant, params (Guid Id, DeviceStatus Status)[] readings)
    {
        using var scope = fx.Services!.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IngestionService>().IngestAsync(tenant,
            readings.Select(r => new DeviceReading(r.Id, r.Status, null, null, null, DateTimeOffset.UtcNow, null)).ToList());
    }

    private List<NotifyEvent> Events(Guid tenant)
    {
        var q = fx.Services!.GetRequiredService<NotificationQueue>();
        var list = new List<NotifyEvent>();
        while (q.Reader.TryRead(out var e)) list.Add(e);
        return list.Where(e => e.TenantId == tenant).ToList();
    }

    private async Task<List<SlaIncident>> IncidentsAsync(Guid tenant)
    {
        using var scope = fx.Services!.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDb>().SlaIncidents.AsNoTracking().Where(i => i.TenantId == tenant).ToListAsync();
    }

    private async Task<SiteView> SiteAsync(Guid tenant)
    {
        using var scope = fx.Services!.CreateScope();
        return Assert.Single((await scope.ServiceProvider.GetRequiredService<DashboardBuilder>().BuildAsync(tenant)).Sites);
    }

    [Fact]
    public async Task Equipamento_em_manutencao_nao_avisa_nem_abre_incidente()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var now = DateTimeOffset.UtcNow;
        await WindowAsync(w, null, w.Printer, now.AddMinutes(-5), now.AddHours(2));
        Events(w.Tenant);

        await IngestAsync(w.Tenant, (w.Printer, DeviceStatus.Down));

        Assert.Empty(Events(w.Tenant));
        Assert.Empty(await IncidentsAsync(w.Tenant));
        var s = await SiteAsync(w.Tenant);
        Assert.Null(s.MaintenanceUntil); // só o equipamento, não a filial
        Assert.NotNull(s.Items.Single(i => i.DeviceId == w.Printer).MaintenanceUntil);
    }

    [Fact]
    public async Task Filial_em_manutencao_silencia_o_link()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var now = DateTimeOffset.UtcNow;
        await WindowAsync(w, w.Site, null, now.AddMinutes(-1), now.AddHours(1));
        Events(w.Tenant);

        await IngestAsync(w.Tenant, (w.Link, DeviceStatus.Down), (w.Printer, DeviceStatus.Down));

        Assert.Empty(Events(w.Tenant));
        Assert.Empty(await IncidentsAsync(w.Tenant));
        Assert.NotNull((await SiteAsync(w.Tenant)).MaintenanceUntil);
    }

    [Fact]
    public async Task Janela_futura_nao_silencia()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var now = DateTimeOffset.UtcNow;
        await WindowAsync(w, null, w.Printer, now.AddHours(1), now.AddHours(2));
        Events(w.Tenant);

        await IngestAsync(w.Tenant, (w.Printer, DeviceStatus.Down));

        Assert.Single(Events(w.Tenant));
        Assert.Single(await IncidentsAsync(w.Tenant));
    }

    [Fact]
    public async Task Fim_da_manutencao_com_equipamento_fora_avisa_e_abre_incidente()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var now = DateTimeOffset.UtcNow;
        var id = await WindowAsync(w, null, w.Printer, now.AddMinutes(-30), now.AddMinutes(10));
        await IngestAsync(w.Tenant, (w.Printer, DeviceStatus.Down));
        Events(w.Tenant);

        using (var scope = fx.Services!.CreateScope())
        {
            var closer = scope.ServiceProvider.GetRequiredService<MaintenanceCloser>();
            Assert.Equal(0, await closer.RunAsync(now, default)); // ainda ativa
            Assert.Equal(1, await closer.RunAsync(now.AddMinutes(11), default));
            Assert.Equal(0, await closer.RunAsync(now.AddMinutes(12), default)); // já tratada
        }

        var ev = Assert.Single(Events(w.Tenant));
        Assert.Equal("Continua fora após a manutenção – Impressora", ev.Title);
        Assert.Equal(AlertLevel.High, ev.Level);
        var inc = Assert.Single(await IncidentsAsync(w.Tenant));
        Assert.Equal(w.Printer, inc.DeviceId);
        using var s2 = fx.Services!.CreateScope();
        Assert.True((await s2.ServiceProvider.GetRequiredService<AppDb>().MaintenanceWindows.FindAsync(id))!.EndProcessed);
    }

    [Fact]
    public async Task Fim_da_manutencao_com_tudo_normal_nao_avisa()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var now = DateTimeOffset.UtcNow;
        await WindowAsync(w, w.Site, null, now.AddMinutes(-30), now.AddMinutes(-1));
        Events(w.Tenant);
        using var scope = fx.Services!.CreateScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<MaintenanceCloser>().RunAsync(now, default));
        Assert.Empty(Events(w.Tenant));
    }

    [Fact]
    public async Task Garantia_e_licenca_avisam_uma_vez_por_marco()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
            SlaReportBuilder.ResolveZone(new SlaSettings().TimeZoneId)).DateTime);
        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var p = await db.Devices.FindAsync(w.Printer);
            p!.WarrantyUntil = today.AddDays(20);
            p.SerialNumber = "SN-123";
            db.Add(new SoftwareLicense { TenantId = w.Tenant, Name = "Antivírus", Quantity = 50, ExpiresAt = today.AddDays(-2) });
            db.Add(new SoftwareLicense { TenantId = w.Tenant, Name = "Office", ExpiresAt = today.AddDays(200) });
            await db.SaveChangesAsync();
        }
        Events(w.Tenant);

        using (var scope = fx.Services!.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ExpiryChecker>().RunAsync(DateTimeOffset.UtcNow, default);
        var ev = Events(w.Tenant).OrderBy(e => e.Title).ToList();
        Assert.Equal(2, ev.Count);
        Assert.Equal("Garantia vence em 20 dias – Impressora", ev[0].Title);
        Assert.Equal(AlertLevel.Warning, ev[0].Level);
        Assert.Contains("SN-123", ev[0].Detail);
        Assert.Equal("Licença vencida há 2 dias – Antivírus", ev[1].Title);
        Assert.Equal(AlertLevel.High, ev[1].Level);

        using (var scope = fx.Services!.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ExpiryChecker>().RunAsync(DateTimeOffset.UtcNow, default);
        Assert.Empty(Events(w.Tenant)); // cada marco avisa uma vez
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

/// <summary>Filial com link principal e backup: status no painel e avisos (ingestão real + DashboardBuilder).</summary>
public class MultiLinkTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private sealed record World(Guid Tenant, string SiteName, Guid L1, Guid L2, Guid Printer);

    /// <summary>
    /// Filial com L1 (Principal, Vivo), L2 (Backup, Claro) e uma impressora, todos já observados Up, e um agente online.
    /// <paramref name="twoLinks"/> = false: só L1 (cenário de hoje).
    /// </summary>
    private async Task<World> SeedAsync(bool twoLinks = true, bool l2Enabled = true, DeviceStatus l2Status = DeviceStatus.Up)
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "ML " + Guid.NewGuid().ToString("N")[..6] };
        var site = new Site { TenantId = t.Id, Name = "Filial " + Guid.NewGuid().ToString("N")[..4] };
        var vivo = new LinkProvider { TenantId = t.Id, Name = "Vivo" };
        var claro = new LinkProvider { TenantId = t.Id, Name = "Claro" };
        var l1 = new Device
        {
            TenantId = t.Id, SiteId = site.Id, Name = "Link Vivo", Ip = "10.2.0.1", Category = DeviceCategory.Firewall,
            IsLink = true, LinkRole = LinkRole.Primary, LinkProviderId = vivo.Id,
        };
        var l2 = new Device
        {
            TenantId = t.Id, SiteId = site.Id, Name = "Link Claro", Ip = "10.2.0.2", Category = DeviceCategory.Firewall,
            IsLink = true, LinkRole = LinkRole.Backup, LinkProviderId = claro.Id, Enabled = l2Enabled,
        };
        var printer = new Device { TenantId = t.Id, SiteId = site.Id, Name = "Impressora", Ip = "10.2.0.10", Category = DeviceCategory.Printer };
        db.AddRange(t, site, vivo, claro, l1, printer);
        if (twoLinks) db.Add(l2);
        db.Add(new NetMap.Server.Data.Agent { TenantId = t.Id, Name = "ag", KeyHash = Guid.NewGuid().ToString("N"), KeyPrefix = "x", LastSeen = DateTimeOffset.UtcNow.AddDays(1) });
        var since = DateTimeOffset.UtcNow.AddDays(-1);
        foreach (var d in twoLinks ? new[] { l1, l2, printer } : [l1, printer])
            db.Add(new DeviceState
            {
                DeviceId = d.Id, TenantId = t.Id, Since = since, LastUpdate = DateTimeOffset.UtcNow,
                Status = d == l2 ? l2Status : DeviceStatus.Up,
            });
        await db.SaveChangesAsync();
        Drain(); // avisos de outros testes desta classe
        return new World(t.Id, site.Name, l1.Id, l2.Id, printer.Id);
    }

    private async Task IngestAsync(Guid tenant, params (Guid Id, DeviceStatus Status)[] readings)
    {
        using var scope = fx.Services!.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IngestionService>().IngestAsync(tenant,
            readings.Select(r => new DeviceReading(r.Id, r.Status, null, null, null, DateTimeOffset.UtcNow, null)).ToList());
    }

    private List<NotifyEvent> Drain()
    {
        var q = fx.Services!.GetRequiredService<NotificationQueue>();
        var list = new List<NotifyEvent>();
        while (q.Reader.TryRead(out var e)) list.Add(e);
        return list;
    }

    private List<NotifyEvent> Events(Guid tenant) => Drain().Where(e => e.TenantId == tenant).ToList();

    private async Task<SiteView> SiteAsync(Guid tenant)
    {
        using var scope = fx.Services!.CreateScope();
        var snap = await scope.ServiceProvider.GetRequiredService<DashboardBuilder>().BuildAsync(tenant);
        return Assert.Single(snap.Sites);
    }

    private static SiteItemView? Item(SiteView s, Guid id) => s.Items.FirstOrDefault(i => i.DeviceId == id);

    [Fact]
    public async Task Primary_down_backup_up()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        await IngestAsync(w.Tenant, (w.L1, DeviceStatus.Down));

        var ev = Assert.Single(Events(w.Tenant));
        Assert.Equal($"Link principal fora – {w.SiteName} no backup (Claro)", ev.Title);
        Assert.Equal(AlertLevel.High, ev.Level);
        Assert.Equal(NotifyKind.DeviceDown, ev.Kind);

        var s = await SiteAsync(w.Tenant);
        Assert.Equal(SiteStatus.Warning, s.Status);
        Assert.Equal(DeviceStatus.Degraded, s.LinkStatus);
        Assert.Null(s.LinkDownSince);
        Assert.Equal("Funcionando no backup (Claro)", s.BackupNote);
        Assert.Equal(0, s.Unreachable);
        Assert.Null(Item(s, w.Printer)); // impressora segue Up (não "sem acesso")
        Assert.Equal(DeviceStatus.Down, Item(s, w.L1)!.Status);

        Assert.Equal(2, s.Links.Count);
        Assert.Equal(new SiteLinkView(w.L1, "Link Vivo", "Vivo", LinkRole.Primary, DeviceStatus.Down), s.Links[0]);
        Assert.Equal(new SiteLinkView(w.L2, "Link Claro", "Claro", LinkRole.Backup, DeviceStatus.Up), s.Links[1]);

        // Volta do principal: aviso Alto próprio (não "Link normalizado", a filial não estava sem link).
        await IngestAsync(w.Tenant, (w.L1, DeviceStatus.Up));
        var back = Assert.Single(Events(w.Tenant));
        Assert.Equal($"Link principal normalizado – {w.SiteName}", back.Title);
        Assert.Equal(AlertLevel.High, back.Level);
        Assert.Equal(NotifyKind.DeviceUp, back.Kind);
        var s2 = await SiteAsync(w.Tenant);
        Assert.Equal(SiteStatus.Ok, s2.Status);
        Assert.Null(s2.BackupNote);
    }

    [Fact]
    public async Task Backup_down_primary_up()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        await IngestAsync(w.Tenant, (w.L2, DeviceStatus.Down));

        var ev = Assert.Single(Events(w.Tenant));
        Assert.Equal($"Link backup fora – {w.SiteName}", ev.Title);
        Assert.Equal(AlertLevel.High, ev.Level);

        var s = await SiteAsync(w.Tenant);
        Assert.Equal(SiteStatus.Warning, s.Status);
        Assert.Null(s.BackupNote); // o principal segue no ar: nada de "no backup"
        Assert.Equal(DeviceStatus.Down, Item(s, w.L2)!.Status); // o backup fora aparece na lista
    }

    [Fact]
    public async Task Two_primaries_one_down_is_not_on_backup()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            (await db.Devices.SingleAsync(d => d.Id == w.L2)).LinkRole = LinkRole.Primary;
            await db.SaveChangesAsync();
        }
        await IngestAsync(w.Tenant, (w.L1, DeviceStatus.Down));

        var ev = Assert.Single(Events(w.Tenant));
        Assert.Equal($"Link principal fora – {w.SiteName}", ev.Title);
        Assert.Equal(AlertLevel.High, ev.Level);
        var s = await SiteAsync(w.Tenant);
        Assert.Equal(SiteStatus.Warning, s.Status);
        Assert.Null(s.BackupNote);
    }

    [Fact]
    public async Task Device_down_with_backup_up_still_notifies()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        await IngestAsync(w.Tenant, (w.L1, DeviceStatus.Down), (w.Printer, DeviceStatus.Down));

        var events = Events(w.Tenant);
        Assert.Equal(2, events.Count);
        Assert.Contains(events, e => e.Title == $"Link principal fora – {w.SiteName} no backup (Claro)" && e.Level == AlertLevel.High);
        var printer = Assert.Single(events, e => e.Subject == w.Printer.ToString());
        Assert.Equal("Equipamento fora", printer.Title);
        Assert.Equal(NotifyKind.DeviceDown, printer.Kind);
        Assert.Equal(DeviceStatus.Down, Item(await SiteAsync(w.Tenant), w.Printer)!.Status); // não "sem acesso"
    }

    [Fact]
    public async Task Both_down_same_batch()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        await IngestAsync(w.Tenant, (w.L1, DeviceStatus.Down), (w.L2, DeviceStatus.Down), (w.Printer, DeviceStatus.Down));

        var ev = Assert.Single(Events(w.Tenant));
        Assert.Equal($"LINK FORA – {w.SiteName}", ev.Title);
        Assert.Equal(AlertLevel.Critical, ev.Level);
        Assert.Equal(NotifyKind.LinkDown, ev.Kind);

        var s = await SiteAsync(w.Tenant);
        Assert.Equal(SiteStatus.LinkDown, s.Status);
        Assert.Equal(DeviceStatus.Down, s.LinkStatus);
        Assert.NotNull(s.LinkDownSince);
        Assert.Null(s.BackupNote);
        Assert.Equal(1, s.Unreachable);
        Assert.Null(Item(s, w.Printer)); // Unreachable não é "problema" da lista

        // Volta de um só link: "Link normalizado" (a filial estava sem link), uma vez.
        await IngestAsync(w.Tenant, (w.L2, DeviceStatus.Up));
        var back = Assert.Single(Events(w.Tenant));
        Assert.Equal($"Link normalizado – {w.SiteName}", back.Title);
        Assert.Equal(NotifyKind.LinkUp, back.Kind);
        var s2 = await SiteAsync(w.Tenant);
        Assert.Equal(SiteStatus.Warning, s2.Status);
        Assert.Equal("Funcionando no backup (Claro)", s2.BackupNote);
    }

    [Fact]
    public async Task Primary_down_then_backup_down_is_link_fora()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        await IngestAsync(w.Tenant, (w.L1, DeviceStatus.Down));
        Events(w.Tenant);
        await IngestAsync(w.Tenant, (w.L2, DeviceStatus.Down), (w.Printer, DeviceStatus.Down));
        var ev = Assert.Single(Events(w.Tenant));
        Assert.Equal($"LINK FORA – {w.SiteName}", ev.Title);
        Assert.Equal(AlertLevel.Critical, ev.Level);
    }

    [Fact]
    public async Task Single_link_unchanged()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(twoLinks: false);
        await IngestAsync(w.Tenant, (w.L1, DeviceStatus.Down));

        var ev = Assert.Single(Events(w.Tenant));
        Assert.Equal($"LINK FORA – {w.SiteName}", ev.Title);
        Assert.Equal(AlertLevel.Critical, ev.Level);
        Assert.Equal(NotifyKind.LinkDown, ev.Kind);
        Assert.Equal("Link Vivo (10.2.0.1) sem resposta.", ev.Detail);

        var s = await SiteAsync(w.Tenant);
        Assert.Equal(SiteStatus.LinkDown, s.Status);
        Assert.Null(s.BackupNote);
        Assert.Single(s.Links);

        await IngestAsync(w.Tenant, (w.L1, DeviceStatus.Up));
        var back = Assert.Single(Events(w.Tenant));
        Assert.Equal($"Link normalizado – {w.SiteName}", back.Title);
    }

    [Fact]
    public async Task Disabled_link_ignored()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(l2Enabled: false, l2Status: DeviceStatus.Down);

        var s = await SiteAsync(w.Tenant);
        Assert.Equal(SiteStatus.Ok, s.Status);
        Assert.Equal(DeviceStatus.Up, s.LinkStatus);
        Assert.Null(s.BackupNote);
        Assert.Equal([w.L1], s.Links.Select(l => l.DeviceId));

        // Queda do único link monitorado = filial sem link (o desativado não "segura").
        await IngestAsync(w.Tenant, (w.L1, DeviceStatus.Down));
        var ev = Assert.Single(Events(w.Tenant));
        Assert.Equal($"LINK FORA – {w.SiteName}", ev.Title);
    }

    [Fact]
    public async Task Backup_note_without_provider()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var l2 = await db.Devices.SingleAsync(d => d.Id == w.L2);
            l2.LinkProviderId = null;
            await db.SaveChangesAsync();
        }
        await IngestAsync(w.Tenant, (w.L1, DeviceStatus.Down));
        var ev = Assert.Single(Events(w.Tenant));
        Assert.Equal($"Link principal fora – {w.SiteName} no backup", ev.Title);
        Assert.Equal("Funcionando no backup", (await SiteAsync(w.Tenant)).BackupNote);
    }

    [Fact]
    public async Task May_be_off_device_down_is_grey_without_alert()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(twoLinks: false);
        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            (await db.Devices.SingleAsync(d => d.Id == w.Printer)).MayBeOff = true;
            await db.SaveChangesAsync();
        }
        await IngestAsync(w.Tenant, (w.Printer, DeviceStatus.Down));

        Assert.Empty(Events(w.Tenant));
        var s = await SiteAsync(w.Tenant);
        Assert.Equal(SiteStatus.Ok, s.Status);
        Assert.Equal(0, s.Problems);
        Assert.Equal(DeviceStatus.Unknown, Item(s, w.Printer)?.Status ?? DeviceStatus.Unknown);
    }
}

using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

/// <summary>Menu Relatórios: computadores (boot, logon, atualizações), equipamentos, links e ocorrências.</summary>
public class ReportTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private static DateTimeOffset Local(int y, int mo, int d, int h, int mi = 0) =>
        new DateTimeOffset(y, mo, d, h, mi, 0, TimeSpan.FromHours(-3)).ToUniversalTime();
    private static readonly DateTimeOffset Now = Local(2026, 12, 10, 12);
    private static readonly DateOnly Dec1 = new(2026, 12, 1), Dec10 = new(2026, 12, 10);

    private sealed record World(Guid Tenant, Guid Site, Guid Pc, Guid Note, Guid Link, Guid Printer);

    private async Task<World> SeedAsync()
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "Rel " + Guid.NewGuid().ToString("N")[..6] };
        var site = new Site { TenantId = t.Id, Name = "Matriz" };
        var pc = new Device { TenantId = t.Id, SiteId = site.Id, Name = "PC-01", Ip = "10.9.0.10", Category = DeviceCategory.Desktop };
        var note = new Device { TenantId = t.Id, SiteId = site.Id, Name = "NOTE-01", Ip = "10.9.0.11", Category = DeviceCategory.Notebook, MayBeOff = true };
        var link = new Device { TenantId = t.Id, SiteId = site.Id, Name = "Link A", Ip = "10.9.0.1", Category = DeviceCategory.Link, IsLink = true, CircuitId = "C-1" };
        var pr = new Device { TenantId = t.Id, SiteId = site.Id, Name = "Impressora", Ip = "10.9.0.20", Category = DeviceCategory.Printer };
        db.AddRange(t, site, pc, note, link, pr,
            new NetMap.Server.Data.Agent { TenantId = t.Id, Name = "ag", KeyHash = Guid.NewGuid().ToString("N"), LastSeen = Local(2026, 11, 1, 8) },
            new SlaSettings { TenantId = t.Id, MeasuredSince = Local(2026, 11, 1, 8) },
            new DeviceState { DeviceId = pc.Id, TenantId = t.Id, Status = DeviceStatus.Up, Since = Local(2026, 11, 1, 8), LastUpdate = Now },
            new DeviceState { DeviceId = note.Id, TenantId = t.Id, Status = DeviceStatus.Down, Since = Local(2026, 12, 8, 18), LastUpdate = Now },
            new DeviceState { DeviceId = link.Id, TenantId = t.Id, Status = DeviceStatus.Up, Since = Local(2026, 12, 5, 12), LastUpdate = Now });
        await db.SaveChangesAsync();
        return new World(t.Id, site.Id, pc.Id, note.Id, link.Id, pr.Id);
    }

    private async Task AddAsync(params object[] rows)
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private async Task<T> RunAsync<T>(Func<ReportBuilder, Task<T>> f)
    {
        using var scope = fx.Services!.CreateScope();
        return await f(new ReportBuilder(scope.ServiceProvider.GetRequiredService<AppDb>()));
    }

    private static MachineInventory Inv(World w, Guid? device, string host, DateTimeOffset boot, LogonInfo? logon, int pending = 3,
        int security = 1, string os = "Windows 10 Pro 22H2") => new()
    {
        TenantId = w.Tenant, DeviceId = device, Hostname = host, OsLabel = os, PendingCount = pending, SecurityCount = security,
        RebootPending = true, CollectedAt = Local(2026, 12, 10, 9),
        DataJson = JsonSerializer.Serialize(new InventoryDetail(new OsInfo("Windows 10 Pro", LastBootAt: boot), [], null, null, null,
            Local(2026, 12, 1, 3), null, logon,
            [new DiskInfo("C:", null, 100, 5), new DiskInfo("D:", null, 500, 400)],
            new SecurityInfo("Microsoft Defender", true, false, FirewallEnabled: true, BitLockerOn: false),
            new HardwareInfo("Dell Inc.", "OptiPlex 7090", "SN1", 16)), JsonDefaults.Options),
    };

    [Fact]
    public async Task Computers_combine_collector_remote_and_monitoring()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        await AddAsync(
            Inv(w, w.Pc, "PC-01", Local(2026, 12, 1, 7), new LogonInfo("EMPRESA\\ana", Local(2026, 12, 9, 17))),
            // Acesso remoto viu outro usuário mais tarde: vale o mais recente.
            new RemoteNode { TenantId = w.Tenant, MeshNodeId = "node//" + Guid.NewGuid().ToString("N"), DeviceId = w.Pc, Hostname = "PC-01",
                Online = true, LoggedUser = "EMPRESA\\bia", LastLoggedUser = "EMPRESA\\bia", LastLoggedAt = Local(2026, 12, 10, 11), UpdatedAt = Now },
            // Máquina sem cadastro: aparece mesmo assim.
            Inv(w, null, "SOLTA-01", Local(2026, 11, 2, 8), null, os: "Windows 11 Pro 24H2"));

        var rows = await RunAsync(b => b.ComputersAsync(w.Tenant, Now, default));

        Assert.Equal(["NOTE-01", "PC-01", "SOLTA-01"], rows.Select(r => r.Name).OrderBy(n => n).ToArray());
        var pc = rows.Single(r => r.Name == "PC-01");
        Assert.True(pc.Registered);
        Assert.Equal(Local(2026, 12, 1, 7), pc.LastBootAt);
        Assert.Equal(9, pc.DaysSinceBoot);
        Assert.Equal(3, pc.Pending);
        Assert.Equal(1, pc.Security);
        Assert.True(pc.RebootPending);
        Assert.True(pc.OsUnsupported);
        Assert.Equal("EMPRESA\\bia", pc.LastLogonUser);
        Assert.Equal(Local(2026, 12, 10, 11), pc.LastLogonAt);
        Assert.Equal("EMPRESA\\bia", pc.CurrentUser);
        Assert.Equal(Now, pc.LastOnlineAt);
        Assert.Equal(0, pc.DaysOffline);
        Assert.True(pc.RemoteOnline);
        Assert.Equal(("C:", 95.0, 5.0, 1), (pc.FullestDrive, pc.FullestUsedPercent, pc.FullestFreeGb, pc.DisksFull));
        Assert.Equal(["Proteção em tempo real desligada"], pc.ProtectionIssues);
        Assert.False(pc.BitLockerOn);
        Assert.Equal("OptiPlex 7090", pc.Hardware!.Model);

        var note = rows.Single(r => r.Name == "NOTE-01");
        Assert.Equal(Local(2026, 12, 8, 18), note.LastOnlineAt); // fora desde 08/12 18h
        Assert.Equal(1, note.DaysOffline);
        Assert.Null(note.Pending);

        var solta = rows.Single(r => r.Name == "SOLTA-01");
        Assert.False(solta.Registered);
        Assert.Null(solta.LastLogonUser);
        Assert.False(solta.OsUnsupported);
    }

    [Fact]
    public async Task Devices_and_links_report_downtime_in_the_period()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        await AddAsync(
            // Link: 2 quedas no período (1 h e 3 h) e uma antes (não conta).
            new Outage { TenantId = w.Tenant, DeviceId = w.Link, SiteId = w.Site, Status = DeviceStatus.Down, StartedAt = Local(2026, 12, 2, 8), EndedAt = Local(2026, 12, 2, 9) },
            new Outage { TenantId = w.Tenant, DeviceId = w.Link, SiteId = w.Site, Status = DeviceStatus.Down, StartedAt = Local(2026, 12, 5, 9), EndedAt = Local(2026, 12, 5, 12) },
            new Outage { TenantId = w.Tenant, DeviceId = w.Link, SiteId = w.Site, Status = DeviceStatus.Down, StartedAt = Local(2026, 11, 20, 9), EndedAt = Local(2026, 11, 20, 12) },
            // Notebook (pode ficar desligado): queda aparece, sem número de disponibilidade.
            new Outage { TenantId = w.Tenant, DeviceId = w.Note, SiteId = w.Site, Status = DeviceStatus.Down, StartedAt = Local(2026, 12, 8, 18) },
            // Unreachable não é queda do equipamento.
            new Outage { TenantId = w.Tenant, DeviceId = w.Printer, SiteId = w.Site, Status = DeviceStatus.Unreachable, StartedAt = Local(2026, 12, 5, 9), EndedAt = Local(2026, 12, 5, 12) });

        var dev = await RunAsync(b => b.DevicesAsync(w.Tenant, Dec1, Dec10, Now, default));
        var link = dev.Rows.Single(r => r.Id == w.Link);
        Assert.True(link.IsLink);
        Assert.Equal(2, link.Outages);
        Assert.Equal(240, link.DownMinutes);
        Assert.Equal(180, link.LongestMinutes);
        // Período medido: 01/12 00h → 10/12 12h = 228 h; fora 4 h.
        Assert.Equal(SlaRules.AvailabilityPercent(TimeSpan.FromHours(228), TimeSpan.FromHours(4), TimeSpan.Zero), link.AvailabilityPercent);
        var note = dev.Rows.Single(r => r.Id == w.Note);
        Assert.Equal(1, note.Outages);
        Assert.Null(note.AvailabilityPercent);
        var printer = dev.Rows.Single(r => r.Id == w.Printer);
        Assert.Equal(0, printer.Outages);
        Assert.Equal(100, printer.AvailabilityPercent);

        var links = await RunAsync(b => b.LinksAsync(w.Tenant, Dec1, Dec10, Now, default));
        var l = Assert.Single(links.Rows);
        Assert.Equal("C-1", l.CircuitId);
        Assert.Equal(2, l.Outages);
        Assert.Equal(120, l.AvgRepairMinutes);
        Assert.Equal(link.AvailabilityPercent, l.AvailabilityPercent);

        var occ = await RunAsync(b => b.OutagesAsync(w.Tenant, Dec1, Dec10, Now, default));
        Assert.Equal(3, occ.Rows.Count); // 2 do link + notebook (Unreachable e a de novembro ficam fora)
        Assert.Equal("NOTE-01", occ.Rows[0].DeviceName); // mais recente primeiro
        Assert.Null(occ.Rows[0].EndedAt);
    }

    [Fact]
    public async Task Reports_only_show_the_requested_company()
    {
        if (fx.ConnectionString is null) return;
        var a = await SeedAsync();
        var b = await SeedAsync();
        await AddAsync(new Outage { TenantId = b.Tenant, DeviceId = b.Link, SiteId = b.Site, Status = DeviceStatus.Down, StartedAt = Local(2026, 12, 2, 8), EndedAt = Local(2026, 12, 2, 9) },
            Inv(b, b.Pc, "PC-01", Local(2026, 12, 1, 7), null));

        var comps = await RunAsync(x => x.ComputersAsync(a.Tenant, Now, default));
        Assert.DoesNotContain(comps, r => r.DeviceId == b.Pc);
        Assert.Null(comps.Single(r => r.DeviceId == a.Pc).Pending);
        var occ = await RunAsync(x => x.OutagesAsync(a.Tenant, Dec1, Dec10, Now, default));
        Assert.Empty(occ.Rows);
        var dev = await RunAsync(x => x.DevicesAsync(a.Tenant, Dec1, Dec10, Now, default));
        Assert.All(dev.Rows, r => Assert.NotEqual(b.Link, r.Id));
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

/// <summary>Coletor de SO/atualizações: vínculo com o equipamento, substituição da coleta e isolamento entre empresas.</summary>
public class InventoryTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-10T12:00:00Z");

    [Fact]
    public void Matches_by_ip_then_hostname_then_name()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid();
        var devices = new List<InventoryService.DeviceRef>
        {
            new(a, "10.0.0.10", "Recepção"),
            new(b, "pc-fin01.empresa.local", "Financeiro"),
            new(c, "10.0.0.99", "PC-RH"),
        };
        Assert.Equal(a, InventoryService.Match(devices, "QUALQUER", null, ["192.168.1.5", "10.0.0.10"]));
        Assert.Equal(b, InventoryService.Match(devices, "PC-FIN01", "empresa.local", ["10.0.0.50"]));
        Assert.Equal(c, InventoryService.Match(devices, "PC-RH", null, ["10.0.0.51"]));
        Assert.Null(InventoryService.Match(devices, "PC-NOVO", null, ["10.0.0.52"]));
    }

    [Theory]
    [InlineData("PC-01", true)]
    [InlineData("pc_financeiro.empresa.local", true)]
    [InlineData("", false)]
    [InlineData("PC 01", false)]
    [InlineData("<script>", false)]
    public void Validates_hostname(string host, bool ok) => Assert.Equal(ok, InventoryService.ValidateHost(host) is null);

    [Fact]
    public void Long_texts_are_cut_and_items_capped()
    {
        var r = new InventoryReport("PC-01",
            Updates: Enumerable.Range(0, 1500).Select(i => new RawUpdate(new string('x', 1000) + i, SizeMb: double.NaN)).ToList(),
            Errors: [new string('e', 5000)]);
        var d = InventoryService.ToDetail(r);
        Assert.Equal(InventoryService.MaxUpdates, d.Updates.Count);
        Assert.All(d.Updates, u => { Assert.True(u.Title.Length <= 300); Assert.Null(u.SizeMb); });
        Assert.Equal(300, d.Errors![0].Length);
        Assert.Null(d.Apps); // winget indisponível continua "desconhecido", não "nenhum programa"
    }

    private IServiceScope Scope(Guid? tenant)
    {
        var scope = fx.Services!.CreateScope();
        if (tenant is { } t) scope.ServiceProvider.GetRequiredService<TenantContext>().Use(t);
        return scope;
    }

    [Fact]
    public async Task Report_links_only_to_devices_of_the_same_company_and_replaces_previous()
    {
        if (fx.ConnectionString is null) return;
        Guid ta, tb, devA, devB;
        using (var s = Scope(null))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            var a = new Tenant { Name = "A" }; var b = new Tenant { Name = "B" };
            var sa = new Site { TenantId = a.Id, Name = "Matriz A" }; var sb = new Site { TenantId = b.Id, Name = "Matriz B" };
            var da = new Device { TenantId = a.Id, SiteId = sa.Id, Name = "PC A", Ip = "10.0.0.20", Category = DeviceCategory.Desktop };
            var dbb = new Device { TenantId = b.Id, SiteId = sb.Id, Name = "PC B", Ip = "10.0.0.30", Category = DeviceCategory.Desktop };
            db.AddRange(a, b, sa, sb, da, dbb);
            await db.SaveChangesAsync();
            (ta, tb, devA, devB) = (a.Id, b.Id, da.Id, dbb.Id);
        }

        // Empresa B envia uma máquina com o IP do PC da empresa A: não pode vincular ao equipamento de A.
        using (var s = Scope(tb))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            var row = await InventoryService.IngestAsync(db, tb, new InventoryReport("PC-X", Ips: ["10.0.0.20"]), Now, default);
            Assert.Null(row.DeviceId);
        }

        using (var s = Scope(ta))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            var report = new InventoryReport("pc-a.empresa.local", "empresa.local", ["10.0.0.20"],
                new OsInfo("Microsoft Windows 11 Pro", "10.0.22631", "22631", "23H2"),
                [new RawUpdate("Cumulativa", "KB1", ["Security Updates"]), new RawUpdate("Defender", Categories: ["Definition Updates"])],
                [new AppUpdate("Google Chrome", "Google.Chrome", "120", "131")], RebootPending: true);
            var row = await InventoryService.IngestAsync(db, ta, report, Now, default);
            Assert.Equal(devA, row.DeviceId);
            Assert.Equal("PC-A", row.Hostname);
            Assert.Equal("Windows 11 Pro 23H2", row.OsLabel);
            Assert.Equal((2, 1, 1), (row.PendingCount, row.SecurityCount, row.AppCount));

            // Nova coleta da mesma máquina substitui a anterior (IP mudou pelo DHCP: mantém o vínculo).
            row = await InventoryService.IngestAsync(db, ta, new InventoryReport("PC-A", Ips: ["10.0.0.77"]), Now.AddDays(1), default);
            Assert.Equal(devA, row.DeviceId);
            Assert.Equal(0, row.PendingCount);
            Assert.Equal(1, await db.MachineInventories.CountAsync());
        }

        // A empresa A não vê a máquina da B.
        using (var s = Scope(ta))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            Assert.DoesNotContain(await db.MachineInventories.ToListAsync(), m => m.TenantId == tb);
        }

        // Cadastrar o equipamento na B vincula a máquina "sem cadastro" pelo nome; excluir desfaz o vínculo.
        using (var s = Scope(tb))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            var site = await db.Sites.FirstAsync();
            var pcx = new Device { TenantId = tb, SiteId = site.Id, Name = "PC-X", Ip = "10.5.5.5", Category = DeviceCategory.Desktop };
            db.Devices.Add(pcx);
            await db.SaveChangesAsync();
            await InventoryService.RelinkAsync(db, tb);
            Assert.Equal(pcx.Id, (await db.MachineInventories.AsNoTracking().FirstAsync()).DeviceId);

            db.Devices.Remove(pcx);
            await db.SaveChangesAsync();
            Assert.Null((await db.MachineInventories.AsNoTracking().FirstAsync()).DeviceId);
        }
        _ = devB;
    }

    [Fact]
    public void ToDetail_keeps_last_logon_and_drops_empty_one()
    {
        var at = new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);
        var d = InventoryService.ToDetail(new InventoryReport("PC-1", LastLogon: new LogonInfo("EMPRESA\\ana", at, "EMPRESA\\ana")));
        Assert.Equal(new LogonInfo("EMPRESA\\ana", at, "EMPRESA\\ana"), d.LastLogon);
        Assert.Null(InventoryService.ToDetail(new InventoryReport("PC-1", LastLogon: new LogonInfo(" ", at))).LastLogon);
        Assert.Null(InventoryService.ToDetail(new InventoryReport("PC-1")).LastLogon);
    }

    [Fact]
    public void ToDetail_keeps_disks_security_and_hardware_and_drops_junk()
    {
        var d = InventoryService.ToDetail(new InventoryReport("PC-1",
            Disks: [new DiskInfo("c:", "Sistema", 237.4, 20.12), new DiskInfo(" ", null, 1, 1), new DiskInfo("C:", null, 1, 1),
                    new DiskInfo("D:", null, double.NaN, -5)],
            Security: new SecurityInfo("Microsoft Defender", true, true, FirewallOffProfiles: [" ", "Public"]),
            Hardware: new HardwareInfo("Dell Inc.", "OptiPlex 7090", "ABC123", 15.8, new string('x', 400))));
        Assert.Equal([new DiskInfo("C:", "Sistema", 237.4, 20.1), new DiskInfo("D:")], d.Disks);
        Assert.Equal(["Public"], d.Security!.FirewallOffProfiles);
        Assert.Equal(150, d.Hardware!.Cpu!.Length);
        Assert.Null(InventoryService.ToDetail(new InventoryReport("PC-1", Disks: [])).Disks);
    }

    [Fact]
    public async Task Disk_full_alerts_once_and_again_when_back_to_normal()
    {
        if (fx.ConnectionString is null) return;
        Guid t;
        using (var s = Scope(null))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            var tenant = new Tenant { Name = "Disco" };
            var site = new Site { TenantId = tenant.Id, Name = "Filial Disco" };
            db.AddRange(tenant, site, new Device { TenantId = tenant.Id, SiteId = site.Id, Name = "PC Disco", Ip = "10.9.9.9", Category = DeviceCategory.Desktop });
            await db.SaveChangesAsync();
            t = tenant.Id;
        }
        using var sc = Scope(t);
        var adb = sc.ServiceProvider.GetRequiredService<AppDb>();
        var queue = new NotificationQueue();
        async Task<List<NotifyEvent>> Send(double? usedC, int day)
        {
            var disks = usedC is { } u ? new List<DiskInfo> { new("C:", null, 100, 100 - u), new("D:", null, 100, 80) } : null;
            await InventoryService.IngestAsync(adb, t, new InventoryReport("PC-DISCO", Ips: ["10.9.9.9"], Disks: disks), Now.AddDays(day), default, queue);
            var list = new List<NotifyEvent>();
            while (queue.Reader.TryRead(out var e)) list.Add(e);
            return list;
        }

        Assert.Empty(await Send(80, 0));
        var full = Assert.Single(await Send(93, 1));
        Assert.Equal(NotifyKind.DiskFull, full.Kind);
        Assert.Equal("Filial Disco", full.SiteName);
        Assert.Contains("PC Disco", full.Title);
        Assert.Contains("93% usado", full.Detail);
        Assert.Equal(AlertLevel.Warning, full.Level);
        Assert.Empty(await Send(95, 2));    // continua cheio: sem novo aviso
        Assert.Empty(await Send(null, 3));  // coletor antigo, sem discos: não mexe
        Assert.Empty(await Send(87, 4));    // entre 85% e 90%: ainda em alerta
        var ok = Assert.Single(await Send(70, 5));
        Assert.Equal(NotifyKind.DiskOk, ok.Kind);
        Assert.False(ok.IsBad);
        Assert.Equal(full.Subject, ok.Subject);
    }
}

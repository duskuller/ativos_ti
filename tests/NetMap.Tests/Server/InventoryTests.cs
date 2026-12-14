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
}

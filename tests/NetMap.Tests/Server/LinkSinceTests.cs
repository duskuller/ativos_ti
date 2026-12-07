using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Endpoints;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

/// <summary>Desde quando o equipamento é link (LinkSince), operadoras com nome repetido e disponibilidade do Histórico.</summary>
public class LinkSinceTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private async Task<(Tenant T, Site S)> SeedAsync()
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "LS " + Guid.NewGuid().ToString("N")[..6] };
        var s = new Site { TenantId = t.Id, Name = "Filial" };
        db.AddRange(t, s);
        await db.SaveChangesAsync();
        return (t, s);
    }

    private IServiceScope Scope(Guid tenant)
    {
        var scope = fx.Services!.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Use(tenant);
        return scope;
    }

    private static ManagementEndpoints.DeviceInput Input(Guid site, bool gateway) => new(site, "Link", null, "10.9.0.1",
        DeviceCategory.Link, CheckMethod.Icmp, null, false, true, false, null, 2, null, null, gateway);

    private static int Status(IResult r) => Assert.IsAssignableFrom<IStatusCodeHttpResult>(r).StatusCode ?? 0;

    [Fact]
    public async Task Toggling_is_gateway_sets_and_clears_link_since()
    {
        if (fx.ConnectionString is null) return;
        var (t, s) = await SeedAsync();
        var device = new Device { TenantId = t.Id };
        var before = DateTimeOffset.UtcNow;
        using (var scope = Scope(t.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            Assert.Null(await ManagementEndpoints.ApplyAsync(db, device, Input(s.Id, gateway: false)));
            Assert.Null(device.LinkSince);
            Assert.Null(await ManagementEndpoints.ApplyAsync(db, device, Input(s.Id, gateway: true)));
            var since = Assert.NotNull(device.LinkSince);
            Assert.True(since >= before && since <= DateTimeOffset.UtcNow);
            // Salvar de novo como link não muda a data.
            Assert.Null(await ManagementEndpoints.ApplyAsync(db, device, Input(s.Id, gateway: true)));
            Assert.Equal(since, device.LinkSince);
            db.Devices.Add(device);
            await db.SaveChangesAsync();
        }
        using (var scope = Scope(t.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var d = await db.Devices.FirstAsync(x => x.Id == device.Id);
            Assert.NotNull(d.LinkSince);
            Assert.Null(await ManagementEndpoints.ApplyAsync(db, d, Input(s.Id, gateway: false)));
            Assert.Null(d.LinkSince);
            Assert.False(d.IsLink);
        }
    }

    private static ManagementEndpoints.DeviceInput Notebook(Guid site, bool? mayBeOff, bool gateway = false) => new(site, "Note", null,
        "10.9.0.50", DeviceCategory.Notebook, CheckMethod.Icmp, null, false, true, false, null, 2, null, null, gateway, MayBeOff: mayBeOff);

    [Fact]
    public async Task May_be_off_defaults_to_true_for_new_notebook_only()
    {
        if (fx.ConnectionString is null) return;
        var (t, s) = await SeedAsync();
        using var scope = Scope(t.Id);
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();

        var a = new Device { TenantId = t.Id };
        Assert.Null(await ManagementEndpoints.ApplyAsync(db, a, Notebook(s.Id, null)));
        Assert.True(a.MayBeOff); // notebook novo: marcado por padrão

        var b = new Device { TenantId = t.Id };
        Assert.Null(await ManagementEndpoints.ApplyAsync(db, b, Notebook(s.Id, false)));
        Assert.False(b.MayBeOff); // escolha explícita vale

        var c = new Device { TenantId = t.Id };
        Assert.Null(await ManagementEndpoints.ApplyAsync(db, c, Notebook(s.Id, true, gateway: true)));
        Assert.False(c.MayBeOff); // link nunca "pode ficar desligado"

        var pc = new Device { TenantId = t.Id };
        Assert.Null(await ManagementEndpoints.ApplyAsync(db, pc, Input(s.Id, gateway: false)));
        Assert.False(pc.MayBeOff);

        // Equipamento já salvo: sem o campo no pedido (cliente antigo), mantém o valor gravado.
        db.Devices.Add(b);
        await db.SaveChangesAsync();
        Assert.Null(await ManagementEndpoints.ApplyAsync(db, b, Notebook(s.Id, null)));
        Assert.False(b.MayBeOff);
    }

    [Fact]
    public async Task Duplicate_provider_name_in_db_is_unique_violation()
    {
        if (fx.ConnectionString is null) return;
        var (t, _) = await SeedAsync();
        using var scope = Scope(t.Id);
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        // Simula dois pedidos ao mesmo tempo: os dois passaram pela validação e gravam o mesmo nome.
        db.LinkProviders.AddRange(new LinkProvider { TenantId = t.Id, Name = "Vivo" }, new LinkProvider { TenantId = t.Id, Name = "Vivo" });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.True(ProviderRules.IsUniqueViolation(ex));
        Assert.False(ProviderRules.IsUniqueViolation(new DbUpdateException("x", new InvalidOperationException())));
    }

    [Fact]
    public async Task Editing_near_duplicate_provider_without_renaming_works()
    {
        if (fx.ConnectionString is null) return;
        var (t, _) = await SeedAsync();
        var a = new LinkProvider { TenantId = t.Id, Name = "Telefônica" };
        var b = new LinkProvider { TenantId = t.Id, Name = "Telefonica" };
        using (var scope = Scope(t.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            db.LinkProviders.AddRange(a, b);
            await db.SaveChangesAsync();
        }
        using (var scope = Scope(t.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var ok = await ManagementEndpoints.UpdateProviderAsync(db, b.Id, new ProviderInput("Telefonica", "0800", null, null, null, null));
            Assert.Equal(200, Status(ok));
            var dup = await ManagementEndpoints.UpdateProviderAsync(db, b.Id, new ProviderInput("TELEFÔNICA", null, null, null, null, null));
            Assert.Equal(400, Status(dup));
            var created = await ManagementEndpoints.CreateProviderAsync(db, t.Id, new ProviderInput("Claro", null, null, null, null, null));
            Assert.Equal(200, Status(created));
        }
    }

    [Fact]
    public async Task History_availability_uses_all_monitored_links_and_link_since()
    {
        if (fx.ConnectionString is null) return;
        var (t, s) = await SeedAsync();
        var now = DateTimeOffset.UtcNow;
        var from = now.AddDays(-10);
        var l1 = new Device { TenantId = t.Id, SiteId = s.Id, Name = "L1", Ip = "10.9.0.1", IsLink = true };
        // Backup marcado como link há 2 dias: não segura a filial antes disso.
        var l2 = new Device { TenantId = t.Id, SiteId = s.Id, Name = "L2", Ip = "10.9.0.2", IsLink = true, LinkRole = LinkRole.Backup,
            LinkSince = now.AddDays(-2) };
        // Link desativado: não entra (sem quedas gravadas pareceria sempre no ar).
        var off = new Device { TenantId = t.Id, SiteId = s.Id, Name = "L3", Ip = "10.9.0.3", IsLink = true, Enabled = false };
        Outage Down(Device d, DateTimeOffset a, DateTimeOffset b) =>
            new() { TenantId = t.Id, DeviceId = d.Id, SiteId = s.Id, Status = DeviceStatus.Down, StartedAt = a, EndedAt = b };
        using (var scope = Scope(t.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            db.AddRange(l1, l2, off,
                Down(l1, now.AddDays(-5), now.AddDays(-5).AddHours(24)),        // backup ainda não era link: conta 24 h
                Down(l1, now.AddDays(-1), now.AddDays(-1).AddHours(6)));       // backup no ar: não conta
            await db.SaveChangesAsync();
        }
        using (var scope = Scope(t.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var row = Assert.Single(await ManagementEndpoints.LinkAvailabilityAsync(db, t.Id, from, now));
            Assert.Equal(90.0, row.Percent, 2); // 24 h fora em 10 dias
        }
    }
}

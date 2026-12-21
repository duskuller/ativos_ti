using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;
using Npgsql;

namespace NetMap.Tests.Server;

/// <summary>
/// Cria um banco PostgreSQL temporário (netmap_test_*) para testar o isolamento entre empresas.
/// Conexão: variável NETMAP_TEST_DB ou localhost netmap/netmap. Sem PostgreSQL, os testes não fazem nada.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly string _admin = Environment.GetEnvironmentVariable("NETMAP_TEST_DB")
        ?? "Host=localhost;Port=5432;Database=netmap;Username=netmap;Password=netmap;Timeout=3";
    private readonly string _name = "netmap_test_" + Guid.NewGuid().ToString("N")[..12];
    public string? ConnectionString { get; private set; }
    public ServiceProvider? Services { get; private set; }

    public async Task InitializeAsync()
    {
        try
        {
            await using (var conn = new NpgsqlConnection(_admin))
            {
                await conn.OpenAsync();
                await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{_name}\"", conn);
                await cmd.ExecuteNonQueryAsync();
            }
            ConnectionString = new NpgsqlConnectionStringBuilder(_admin) { Database = _name }.ConnectionString;

            var sc = new ServiceCollection();
            sc.AddLogging();
            sc.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            sc.AddHttpContextAccessor();
            sc.AddScoped<TenantContext>();
            sc.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
            sc.AddDbContext<AppDb>(o => o.UseNpgsql(ConnectionString));
            sc.AddSignalR();
            sc.AddSingleton<StatusBroadcaster>();
            sc.AddSingleton<NotificationQueue>();
            sc.AddScoped<DashboardBuilder>();
            sc.AddScoped<IngestionService>();
            sc.AddScoped<SlaTracker>();
            sc.AddScoped<ExpiryChecker>();
            sc.AddScoped<MaintenanceCloser>();
            Services = sc.BuildServiceProvider();

            using var scope = Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AppDb>().Database.MigrateAsync();
        }
        catch (Exception ex) when (ex is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException)
        {
            ConnectionString = null; // sem banco disponível
        }
    }

    public async Task DisposeAsync()
    {
        if (Services is not null) await Services.DisposeAsync();
        if (ConnectionString is null) return;
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(_admin);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
    }
}

public class TenantIsolationTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private sealed record World(Guid A, Guid B, Guid SiteA, Guid SiteB, Guid DevA, Guid SwitchB, Guid DevB, Guid UserA, string TvTokenA);

    /// <summary>Escopo "como numa requisição" da empresa indicada (null = serviço em segundo plano, sem filtro).</summary>
    private IServiceScope Scope(Guid? tenant)
    {
        var scope = fx.Services!.CreateScope();
        if (tenant is { } t) scope.ServiceProvider.GetRequiredService<TenantContext>().Use(t);
        return scope;
    }

    private async Task<World> SeedAsync()
    {
        using var scope = Scope(null);
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var ta = new Tenant { Name = "A" };
        var tb = new Tenant { Name = "B" };
        var sa = new Site { TenantId = ta.Id, Name = "Matriz A", IsHeadquarters = true };
        var sb = new Site { TenantId = tb.Id, Name = "Matriz B", IsHeadquarters = true };
        var da = new Device { TenantId = ta.Id, SiteId = sa.Id, Name = "FW A", Ip = "10.0.0.1", Category = DeviceCategory.Firewall };
        var swb = new Device { TenantId = tb.Id, SiteId = sb.Id, Name = "SW B", Ip = "10.9.0.2", Category = DeviceCategory.Switch };
        var db1 = new Device { TenantId = tb.Id, SiteId = sb.Id, Name = "FW B", Ip = "10.9.0.1", Category = DeviceCategory.Firewall, IsCritical = true };
        var provB = new LinkProvider { TenantId = tb.Id, Name = "Operadora B" };
        db1.IsLink = true;
        db1.LinkProviderId = provB.Id;
        var ua = new User { TenantId = ta.Id, Email = $"a-{Guid.NewGuid():N}@x.com", Name = "A", Role = UserRole.Admin, PasswordHash = "x" };
        db.AddRange(ta, tb, sa, sb, provB, da, swb, db1, ua,
            new User { TenantId = tb.Id, Email = $"b-{Guid.NewGuid():N}@x.com", Name = "B", PasswordHash = "x" },
            new NetMap.Server.Data.Agent { TenantId = tb.Id, Name = "ag B", KeyHash = Guid.NewGuid().ToString("N") },
            new NotificationChannel { TenantId = tb.Id, Name = "ch B", Target = "b@x.com" },
            new Outage { TenantId = tb.Id, DeviceId = db1.Id, SiteId = sb.Id, Status = DeviceStatus.Down, StartedAt = DateTimeOffset.UtcNow },
            new DeviceState { TenantId = tb.Id, DeviceId = db1.Id, Status = DeviceStatus.Up, Since = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        return new World(ta.Id, tb.Id, sa.Id, sb.Id, da.Id, swb.Id, db1.Id, ua.Id, ta.TvToken);
    }

    [Fact]
    public async Task Request_scope_only_sees_its_own_tenant()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using var scope = Scope(w.A);
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();

        Assert.All(await db.Sites.ToListAsync(), s => Assert.Equal(w.A, s.TenantId));
        Assert.All(await db.Devices.ToListAsync(), d => Assert.Equal(w.A, d.TenantId));
        Assert.All(await db.Users.ToListAsync(), u => Assert.Equal(w.A, u.TenantId));
        Assert.DoesNotContain(await db.Agents.ToListAsync(), a => a.TenantId == w.B);
        Assert.DoesNotContain(await db.Channels.ToListAsync(), c => c.TenantId == w.B);
        Assert.DoesNotContain(await db.Outages.ToListAsync(), o => o.TenantId == w.B);
        Assert.DoesNotContain(await db.DeviceStates.ToListAsync(), s => s.TenantId == w.B);
        Assert.DoesNotContain(await db.LinkProviders.ToListAsync(), p => p.TenantId == w.B);

        // Referências por id de outra empresa (usadas na validação de DeviceInput/SiteInput) não são encontradas.
        Assert.False(await db.Sites.AnyAsync(s => s.Id == w.SiteB));
        Assert.False(await db.Devices.AnyAsync(d => d.Id == w.SwitchB && d.Category == DeviceCategory.Switch));
        Assert.Null(await db.Devices.FirstOrDefaultAsync(d => d.Id == w.DevB));
    }

    [Fact]
    public async Task Bulk_type_change_only_reaches_own_devices()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using (var scope = Scope(w.A))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            // Mesma consulta da rota POST /api/devices/type, com ids das duas empresas.
            var ids = new List<Guid> { w.DevA, w.SwitchB, w.DevB };
            var devices = await db.Devices.Where(d => ids.Contains(d.Id)).ToListAsync();
            Assert.Equal([w.DevA], devices.Select(d => d.Id));
            foreach (var d in devices) DeviceTypeChange.Apply(d, DeviceCategory.Desktop, null);
            await db.SaveChangesAsync();
        }
        using (var scope = Scope(null))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            Assert.Equal(DeviceCategory.Switch, (await db.Devices.FirstAsync(d => d.Id == w.SwitchB)).Category);
            Assert.Equal(DeviceCategory.Firewall, (await db.Devices.FirstAsync(d => d.Id == w.DevB)).Category);
            Assert.Equal(DeviceCategory.Desktop, (await db.Devices.FirstAsync(d => d.Id == w.DevA)).Category);
        }
    }

    [Fact]
    public async Task Provider_of_another_tenant_is_not_found_and_delete_nulls_links()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        Guid provA, provB;
        using (var s = Scope(null))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            provB = (await db.LinkProviders.FirstAsync(p => p.TenantId == w.B)).Id;
            var pa = new LinkProvider { TenantId = w.A, Name = "Operadora A" };
            provA = pa.Id;
            db.Add(pa);
            var dev = await db.Devices.FirstAsync(d => d.Id == w.DevA);
            dev.IsLink = true; dev.LinkProviderId = pa.Id;
            await db.SaveChangesAsync();
        }
        using (var s = Scope(w.A))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            Assert.True(await ProviderRules.BelongsAsync(db, provA));
            Assert.False(await ProviderRules.BelongsAsync(db, provB));
            Assert.Equal(1, await ProviderRules.DeleteAsync(db, provA));
            Assert.Equal(0, await ProviderRules.DeleteAsync(db, provB)); // de outra empresa: nada
        }
        using (var s = Scope(null))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            Assert.Null((await db.Devices.AsNoTracking().FirstAsync(d => d.Id == w.DevA)).LinkProviderId);
            Assert.True(await db.LinkProviders.AnyAsync(p => p.Id == provB));
        }
    }

    [Fact]
    public async Task Unauthenticated_request_sees_nothing()
    {
        if (fx.ConnectionString is null) return;
        await SeedAsync();
        using var scope = fx.Services!.CreateScope();
        var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        http.HttpContext = new DefaultHttpContext(); // requisição sem login
        try
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            Assert.Empty(await db.Devices.ToListAsync());
            Assert.Empty(await db.Users.ToListAsync());
        }
        finally { http.HttpContext = null; }
    }

    [Fact]
    public async Task Bulk_updates_and_deletes_respect_the_tenant_filter()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using (var scope = Scope(w.A))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            // Mesmo padrão do cadastro de unidade ("só uma matriz") e da exclusão de equipamento.
            await db.Sites.Where(s => s.IsHeadquarters).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsHeadquarters, false));
            await db.Devices.Where(d => d.Id == w.DevB).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsLink, false));
            Assert.Equal(0, await db.LinkProviders.ExecuteDeleteAsync());
            Assert.Equal(0, await db.Channels.ExecuteDeleteAsync());
            Assert.Equal(0, await db.Agents.ExecuteDeleteAsync());
        }
        using (var scope = Scope(null))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var siteB = await db.Sites.SingleAsync(s => s.Id == w.SiteB);
            Assert.True(siteB.IsHeadquarters);
            Assert.True((await db.Devices.SingleAsync(d => d.Id == w.DevB)).IsLink);
            Assert.True(await db.LinkProviders.AnyAsync(p => p.TenantId == w.B));
            Assert.True(await db.Channels.AnyAsync(c => c.TenantId == w.B));
            Assert.True(await db.Agents.AnyAsync(a => a.TenantId == w.B));
        }
    }

    [Fact]
    public async Task Agent_of_one_tenant_cannot_change_devices_of_another()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using (var scope = Scope(w.A))
        {
            var ingestion = scope.ServiceProvider.GetRequiredService<IngestionService>();
            await ingestion.IngestAsync(w.A,
            [
                new DeviceReading(w.DevB, DeviceStatus.Down, "forjado", null, null, DateTimeOffset.UtcNow, null),
                new DeviceReading(w.DevA, DeviceStatus.Down, "ok", null, null, DateTimeOffset.UtcNow, null),
            ]);
        }
        using (var scope = Scope(null))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            Assert.Equal(DeviceStatus.Up, (await db.DeviceStates.SingleAsync(s => s.DeviceId == w.DevB)).Status);
            Assert.Equal(DeviceStatus.Down, (await db.DeviceStates.SingleAsync(s => s.DeviceId == w.DevA)).Status);
            Assert.Equal(1, await db.Outages.CountAsync(o => o.DeviceId == w.DevB));
        }
    }

    [Fact]
    public async Task Dashboard_only_contains_the_requested_tenant()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using var scope = Scope(null); // como o StatusBroadcaster (sem filtro): o builder precisa filtrar sozinho
        var snap = await scope.ServiceProvider.GetRequiredService<DashboardBuilder>().BuildAsync(w.A);
        Assert.Equal("A", snap.TenantName);
        Assert.Single(snap.Sites);
        Assert.Equal(w.SiteA, snap.Sites[0].Id);
        Assert.Equal(1, snap.Totals.Devices);
        Assert.Empty(snap.RecentEvents);
    }

    [Fact]
    public async Task Sessions_are_revalidated_against_the_database()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using var scope = Scope(null);
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var fp = SessionValidation.TvFingerprint(w.TvTokenA);

        Assert.True(await SessionValidation.IsValidAsync(db, w.A, "tv", "Viewer", fp));
        Assert.False(await SessionValidation.IsValidAsync(db, w.B, "tv", "Viewer", fp)); // outra empresa
        Assert.False(await SessionValidation.IsValidAsync(db, w.A, "tv", "Admin", fp));
        Assert.False(await SessionValidation.IsValidAsync(db, w.A, "tv", "Viewer", null)); // cookie antigo sem impressão digital

        var tenant = await db.Tenants.SingleAsync(t => t.Id == w.A);
        tenant.TvToken = Keys.NewTvToken(); // admin gerou um link novo
        await db.SaveChangesAsync();
        Assert.False(await SessionValidation.IsValidAsync(db, w.A, "tv", "Viewer", fp));

        var uid = w.UserA.ToString();
        var user = await db.Users.SingleAsync(u => u.Id == w.UserA);
        var stamp = SessionValidation.StampOf(user.SecurityStamp);
        Assert.True(await SessionValidation.IsValidAsync(db, w.A, uid, "Admin", null, default, stamp));
        Assert.False(await SessionValidation.IsValidAsync(db, w.A, uid, "Admin", null)); // cookie sem carimbo
        Assert.False(await SessionValidation.IsValidAsync(db, w.B, uid, "Admin", null, default, stamp)); // empresa trocada
        user.SecurityStamp = Guid.NewGuid().ToString("N"); // trocou a senha
        await db.SaveChangesAsync();
        Assert.False(await SessionValidation.IsValidAsync(db, w.A, uid, "Admin", null, default, stamp));
        stamp = SessionValidation.StampOf(user.SecurityStamp);
        user.Role = UserRole.Viewer; // rebaixado
        await db.SaveChangesAsync();
        Assert.False(await SessionValidation.IsValidAsync(db, w.A, uid, "Admin", null, default, stamp));
        db.Users.Remove(user);
        await db.SaveChangesAsync();
        Assert.False(await SessionValidation.IsValidAsync(db, w.A, uid, "Viewer", null, default, stamp));
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NetMap.Server.Data;
using Npgsql;

namespace NetMap.Tests.Server;

/// <summary>
/// Migration OperadorasMultiLink: converte a "porta de entrada" (Site.GatewayDeviceId) em Device.IsLink e o texto
/// livre Site.LinkProvider em operadoras cadastradas (uma por nome, por empresa). Banco temporário próprio, porque
/// migra passo a passo. Sem PostgreSQL, o teste não faz nada.
/// </summary>
public class LinkMigrationTests
{
    private const string PreviousMigration = "20261204181903_CategoryLabels";
    private const string NewMigration = "OperadorasMultiLink";

    private sealed class NoTenant : ITenantContext { public Guid? TenantId => null; }

    [Fact]
    public async Task Migration_converts_gateways_and_provider_names()
    {
        var admin = Environment.GetEnvironmentVariable("NETMAP_TEST_DB")
            ?? "Host=localhost;Port=5432;Database=netmap;Username=netmap;Password=netmap;Timeout=3";
        var name = "netmap_test_" + Guid.NewGuid().ToString("N")[..12];
        try
        {
            await using var conn = new NpgsqlConnection(admin);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", conn);
            await cmd.ExecuteNonQueryAsync();
        }
        catch (Exception ex) when (ex is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException)
        {
            return; // sem banco disponível
        }

        var cs = new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
        try
        {
            await RunAsync(cs);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var conn = new NpgsqlConnection(admin);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    private static async Task RunAsync(string cs)
    {
        var options = new DbContextOptionsBuilder<AppDb>().UseNpgsql(cs).Options;
        await using (var db = new AppDb(options, new NoTenant()))
            await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);

        Guid ta = Guid.NewGuid(), tb = Guid.NewGuid();
        Guid f1 = Guid.NewGuid(), f2 = Guid.NewGuid(), f3 = Guid.NewGuid(), f4 = Guid.NewGuid(), f5 = Guid.NewGuid();
        Guid g1 = Guid.NewGuid(), g2 = Guid.NewGuid(), g4 = Guid.NewGuid(), g5 = Guid.NewGuid();
        Guid pc1 = Guid.NewGuid(), pc3 = Guid.NewGuid(), pc5 = Guid.NewGuid();

        await using (var conn = new NpgsqlConnection(cs))
        {
            await conn.OpenAsync();
            async Task Exec(string sql, params (string, object?)[] args)
            {
                await using var cmd = new NpgsqlCommand(sql, conn);
                foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
                await cmd.ExecuteNonQueryAsync();
            }
            async Task Tenant(Guid id, string n) => await Exec(
                """INSERT INTO "Tenants" ("Id","Name","TvToken","CreatedAt","DisabledCategories","SmtpPort","SmtpUseStartTls") VALUES (@id,@n,@tv,now(),'{}',587,true)""",
                ("id", id), ("n", n), ("tv", Guid.NewGuid().ToString("N")));
            async Task Site(Guid id, Guid t, string n, string? provider) => await Exec(
                """INSERT INTO "Sites" ("Id","TenantId","Name","IsHeadquarters","LinkProvider") VALUES (@id,@t,@n,false,@p)""",
                ("id", id), ("t", t), ("n", n), ("p", provider));
            async Task Device(Guid id, Guid t, Guid site, string n) => await Exec(
                """
                INSERT INTO "Devices" ("Id","TenantId","SiteId","Name","Ip","Category","Method","IsCritical","Enabled","SnmpEnabled",
                    "SnmpVersion","MonitorResources","CpuLimit","MemoryLimit","DiskLimit","UpsWarnBelowPercent","SensorDivisor",
                    "TempWarnAbove","TempCriticalAbove")
                VALUES (@id,@t,@s,@n,'10.0.0.1',0,0,false,true,false,2,false,90,90,90,30,1,32,40)
                """,
                ("id", id), ("t", t), ("s", site), ("n", n));
            async Task Gateway(Guid site, Guid dev) => await Exec(
                """UPDATE "Sites" SET "GatewayDeviceId" = @d WHERE "Id" = @s""", ("d", dev), ("s", site));

            await Tenant(ta, "Empresa A");
            await Tenant(tb, "Empresa B");
            await Site(f1, ta, "F1", "Vivo");
            await Site(f2, ta, "F2", "vivo ");
            await Site(f3, ta, "F3", "Claro");
            await Site(f4, ta, "F4", null);
            await Site(f5, tb, "F5", "Vivo");
            await Device(g1, ta, f1, "G1"); await Device(pc1, ta, f1, "PC1");
            await Device(g2, ta, f2, "G2");
            await Device(pc3, ta, f3, "PC3");
            await Device(g4, ta, f4, "G4");
            await Device(g5, tb, f5, "G5"); await Device(pc5, tb, f5, "PC5");
            await Gateway(f1, g1); await Gateway(f2, g2); await Gateway(f4, g4); await Gateway(f5, g5);
        }

        await using (var db = new AppDb(options, new NoTenant()))
            await db.GetService<IMigrator>().MigrateAsync(NewMigration);

        await using (var conn = new NpgsqlConnection(cs))
        {
            await conn.OpenAsync();
            async Task<List<(Guid Id, bool IsLink, Guid? Provider)>> Devices()
            {
                var list = new List<(Guid, bool, Guid?)>();
                await using var cmd = new NpgsqlCommand("""SELECT "Id","IsLink","LinkProviderId" FROM "Devices" """, conn);
                await using var r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync()) list.Add((r.GetGuid(0), r.GetBoolean(1), r.IsDBNull(2) ? null : r.GetGuid(2)));
                return list;
            }
            async Task<List<(Guid Id, string Name)>> Providers(Guid tenant)
            {
                var list = new List<(Guid, string)>();
                await using var cmd = new NpgsqlCommand("""SELECT "Id","Name" FROM "LinkProviders" WHERE "TenantId" = @t""", conn);
                cmd.Parameters.AddWithValue("t", tenant);
                await using var r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync()) list.Add((r.GetGuid(0), r.GetString(1)));
                return list;
            }

            var devices = (await Devices()).ToDictionary(d => d.Id);
            Assert.True(devices[g1].IsLink && devices[g2].IsLink && devices[g4].IsLink && devices[g5].IsLink);
            Assert.Equal(4, devices.Values.Count(d => d.IsLink));

            var provA = await Providers(ta);
            var provB = await Providers(tb);
            // Qual grafia sobra ("Vivo"/"vivo") depende da ordenação (collation) do banco: compara sem maiúsculas.
            Assert.Equal(["claro", "vivo"], provA.Select(p => p.Name.ToLowerInvariant()).Order(StringComparer.Ordinal).ToArray());
            Assert.Equal(["vivo"], provB.Select(p => p.Name.ToLowerInvariant()).ToArray());
            var vivoA = provA.Single(p => p.Name.Equals("Vivo", StringComparison.OrdinalIgnoreCase)).Id;
            var vivoB = provB.Single().Id;
            Assert.NotEqual(vivoA, vivoB);

            Assert.Equal(vivoA, devices[g1].Provider);
            Assert.Equal(vivoA, devices[g2].Provider);
            Assert.Null(devices[g4].Provider);
            Assert.Equal(vivoB, devices[g5].Provider);
            // Claro (F3 sem porta de entrada) existe, mas sem link.
            var claroA = provA.Single(p => p.Name == "Claro").Id;
            Assert.DoesNotContain(devices.Values, d => d.Provider == claroA);
            Assert.All(new[] { pc1, pc3, pc5 }, id => Assert.Null(devices[id].Provider));
        }
    }
}

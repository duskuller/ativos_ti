using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NetMap.Server.Data;
using NetMap.Server.Services;
using Npgsql;

namespace NetMap.Tests.Server;

/// <summary>
/// Atualização de versão com banco "meio atualizado": caso real 1.1.2 -> 1.1.7 em que a coluna Tenants.MeshGroupId já
/// existia sem a migração registrada e o servidor não subia (500.30 no IIS). As migrações novas precisam tolerar isso.
/// </summary>
public class MigrationUpgradeTests
{
    private const string AntesDoColetor = "20261207194028_MayBeOff";

    [Fact]
    public async Task Atualiza_banco_que_ja_tem_parte_das_colunas_novas()
    {
        var admin = Environment.GetEnvironmentVariable("NETMAP_TEST_DB")
            ?? "Host=localhost;Port=5432;Database=netmap;Username=netmap;Password=netmap;Timeout=3";
        var name = "netmap_test_upg_" + Guid.NewGuid().ToString("N")[..10];
        try
        {
            await using var c = new NpgsqlConnection(admin);
            await c.OpenAsync();
            await new NpgsqlCommand($"CREATE DATABASE \"{name}\"", c).ExecuteNonQueryAsync();
        }
        catch (Exception ex) when (ex is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException) { return; } // sem PostgreSQL

        var cs = new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
        try
        {
            var opts = new DbContextOptionsBuilder<AppDb>().UseNpgsql(cs).Options;
            await using (var db = new AppDb(opts, new TenantContext(new Microsoft.AspNetCore.Http.HttpContextAccessor())))
            {
                await db.GetService<IMigrator>().MigrateAsync(AntesDoColetor); // banco como na 1.1.2
                // Restos de uma tentativa anterior que não terminou (como no servidor do dono).
                await db.Database.ExecuteSqlRawAsync("""
                    ALTER TABLE "Tenants" ADD "MeshGroupId" character varying(100);
                    ALTER TABLE "Tenants" ADD "CollectorKeyHash" text;
                    CREATE TABLE "RemoteSettings" ("Id" uuid NOT NULL, "TenantId" uuid NOT NULL, "PromptUser" boolean NOT NULL,
                        "AllowFiles" boolean NOT NULL, CONSTRAINT "PK_RemoteSettings" PRIMARY KEY ("Id"));
                    """);
            }
            await using (var db = new AppDb(opts, new TenantContext(new Microsoft.AspNetCore.Http.HttpContextAccessor())))
            {
                await db.Database.MigrateAsync(); // não pode lançar
                Assert.Empty(await db.Database.GetPendingMigrationsAsync());
                Assert.Equal(0, await db.Set<Tenant>().IgnoreQueryFilters().CountAsync(t => t.MeshGroupId != null || t.RemoteKeyHash != null));
                Assert.Equal(0, await db.Set<RemoteSettings>().IgnoreQueryFilters().CountAsync());
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var c = new NpgsqlConnection(admin);
            await c.OpenAsync();
            await new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", c).ExecuteNonQueryAsync();
        }
    }
}

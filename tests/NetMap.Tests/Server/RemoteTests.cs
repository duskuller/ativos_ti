using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

/// <summary>Acesso remoto: isolamento entre empresas, vínculo com equipamentos e histórico.</summary>
public partial class RemoteTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-10T12:00:00Z");

    private IServiceScope Scope(Guid? tenant)
    {
        var scope = fx.Services!.CreateScope();
        if (tenant is { } t) scope.ServiceProvider.GetRequiredService<TenantContext>().Use(t);
        return scope;
    }

    [Fact]
    public async Task Nos_e_sessoes_isolados_por_empresa_e_exclusao_do_equipamento_mantem_historico()
    {
        if (fx.ConnectionString is null) return;
        Guid ta, tb, devA;
        using (var s = Scope(null))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            var a = new Tenant { Name = "RA" }; var b = new Tenant { Name = "RB" };
            var sa = new Site { TenantId = a.Id, Name = "Matriz" };
            var da = new Device { TenantId = a.Id, SiteId = sa.Id, Name = "PC-RA", Ip = "10.9.0.20", Category = DeviceCategory.Desktop };
            db.AddRange(a, b, sa, da);
            db.RemoteNodes.Add(new RemoteNode { TenantId = a.Id, MeshNodeId = "node//A1", DeviceId = da.Id, Hostname = "PC-RA", UpdatedAt = Now });
            db.RemoteNodes.Add(new RemoteNode { TenantId = b.Id, MeshNodeId = "node//B1", Hostname = "PC-RA", UpdatedAt = Now });
            db.RemoteSessions.Add(new RemoteSession { TenantId = a.Id, DeviceId = da.Id, DeviceName = "PC-RA", UserId = Guid.NewGuid(), UserName = "João", StartedAt = Now });
            db.RemoteSettings.Add(new RemoteSettings { TenantId = a.Id });
            await db.SaveChangesAsync();
            (ta, tb, devA) = (a.Id, b.Id, da.Id);
        }

        using (var s = Scope(tb))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            Assert.Equal(["node//B1"], await db.RemoteNodes.Select(n => n.MeshNodeId).ToListAsync());
            Assert.Empty(await db.RemoteSessions.ToListAsync());
            Assert.Empty(await db.RemoteSettings.ToListAsync());
        }

        using (var s = Scope(ta))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            var settings = await db.RemoteSettings.SingleAsync();
            Assert.True(settings.PromptUser);
            Assert.False(settings.AllowFiles);
            db.Devices.Remove(await db.Devices.SingleAsync(d => d.Id == devA));
            await db.SaveChangesAsync();
        }

        using (var s = Scope(ta))
        {
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            var sess = await db.RemoteSessions.SingleAsync();
            Assert.Null(sess.DeviceId);
            Assert.Equal("PC-RA", sess.DeviceName);
            Assert.Equal(RemoteSessionResult.Requested, sess.Result);
            Assert.Null((await db.RemoteNodes.SingleAsync()).DeviceId);
        }
    }
}

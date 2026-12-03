using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

public class SlaTrackerTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Settings_created_once_with_measured_since()
    {
        if (fx.ConnectionString is null) return;
        var tenantId = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

        using var scope1 = fx.Services!.CreateScope();
        using var scope2 = fx.Services!.CreateScope();
        var db = scope2.ServiceProvider.GetRequiredService<AppDb>();
        var first = await SlaSettingsStore.GetOrCreateAsync(scope1.ServiceProvider.GetRequiredService<AppDb>(), tenantId, t0, default);
        var second = await SlaSettingsStore.GetOrCreateAsync(db, tenantId, t0.AddDays(5), default);

        Assert.Equal(first.TenantId, second.TenantId);
        Assert.Equal(t0, second.MeasuredSince);
        Assert.Equal(1, await db.Set<SlaSettings>().CountAsync(s => s.TenantId == tenantId));
        Assert.Equal(240, second.CriticalMinutes);
        Assert.Equal(480, second.HighMinutes);
        Assert.Equal(1440, second.WarningMinutes);
        Assert.False(second.BusinessHoursOnly);
        Assert.Equal(new TimeOnly(8, 0), second.BusinessStart);
        Assert.Equal(new TimeOnly(18, 0), second.BusinessEnd);
        Assert.Equal([1, 2, 3, 4, 5, 6], second.BusinessDays);
        Assert.Equal("America/Fortaleza", second.TimeZoneId);
        Assert.Equal(99.5, second.AvailabilityTargetPercent);
        Assert.False(second.ReportEnabled);
        Assert.False(second.ShowOnTv);
        Assert.Equal(SlaCalendar.Default, second.ToCalendar());
    }

    [Fact]
    public async Task Concurrent_first_calls_create_a_single_row()
    {
        if (fx.ConnectionString is null) return;
        for (var i = 0; i < 5; i++)
        {
            var tenantId = Guid.NewGuid();
            var t0 = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
            using var s1 = fx.Services!.CreateScope();
            using var s2 = fx.Services!.CreateScope();
            var db1 = s1.ServiceProvider.GetRequiredService<AppDb>();
            var db2 = s2.ServiceProvider.GetRequiredService<AppDb>();
            // Aquece as conexões para as duas chamadas realmente correrem em paralelo.
            await db1.Database.OpenConnectionAsync(); await db2.Database.OpenConnectionAsync();

            var results = await Task.WhenAll(
                Task.Run(() => SlaSettingsStore.GetOrCreateAsync(db1, tenantId, t0, default)),
                Task.Run(() => SlaSettingsStore.GetOrCreateAsync(db2, tenantId, t0.AddMinutes(1), default)));

            Assert.Equal(results[0].MeasuredSince, results[1].MeasuredSince);
            using var s3 = fx.Services!.CreateScope();
            Assert.Equal(1, await s3.ServiceProvider.GetRequiredService<AppDb>().SlaSettings.CountAsync(x => x.TenantId == tenantId));
        }
    }

    // ---- SlaTracker (incidentes automáticos a partir da ingestão real) ----

    private sealed record World(Guid Tenant, Guid Site, Guid Gateway, List<Guid> Devices);

    private async Task<World> SeedAsync(int devices = 1, bool criticalFirst = false)
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "SLA " + Guid.NewGuid().ToString("N")[..6] };
        var site = new Site { TenantId = t.Id, Name = "Filial" };
        var gw = new Device { TenantId = t.Id, SiteId = site.Id, Name = "FW", Ip = "10.1.0.1", Category = DeviceCategory.Firewall };
        site.GatewayDeviceId = gw.Id;
        var list = Enumerable.Range(0, devices).Select(i => new Device
        {
            TenantId = t.Id, SiteId = site.Id, Name = $"PC {i}", Ip = $"10.1.0.{10 + i}",
            Category = DeviceCategory.Desktop, IsCritical = criticalFirst && i == 0,
        }).ToList();
        db.AddRange(t, site, gw);
        db.AddRange(list);
        await db.SaveChangesAsync();
        return new World(t.Id, site.Id, gw.Id, list.Select(d => d.Id).ToList());
    }

    private async Task IngestAsync(Guid tenant, params (Guid Id, DeviceStatus Status)[] readings)
    {
        using var scope = fx.Services!.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IngestionService>().IngestAsync(tenant,
            readings.Select(r => new DeviceReading(r.Id, r.Status, null, null, null, DateTimeOffset.UtcNow, null)).ToList());
    }

    private async Task<List<SlaIncident>> IncidentsAsync(Guid tenant)
    {
        using var scope = fx.Services!.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDb>().SlaIncidents.AsNoTracking()
            .Where(i => i.TenantId == tenant).OrderBy(i => i.Id).ToListAsync();
    }

    private async Task UpdateAsync(Func<AppDb, Task> change)
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        await change(db);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Link_down_creates_one_incident_and_absorbs_devices()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(15);
        await IngestAsync(w.Tenant, [(w.Gateway, DeviceStatus.Down), .. w.Devices.Select(d => (d, DeviceStatus.Down))]);

        var inc = Assert.Single(await IncidentsAsync(w.Tenant));
        Assert.Equal(w.Gateway, inc.DeviceId);
        Assert.Equal(SlaIncidentState.Open, inc.State);
        Assert.Equal(SlaLevel.Critical, inc.Level);
        Assert.Equal(SlaCause.Operadora, inc.Cause);
        Assert.Equal(240, inc.TargetMinutes);
        Assert.Equal(SlaCalendar.Default.Serialize(), inc.Calendar);
        Assert.Equal("FW", inc.DeviceName);
        Assert.Equal(w.Site, inc.SiteId);
    }

    [Fact]
    public async Task Device_down_one_minute_before_link_is_absorbed()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(2);
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down), (w.Devices[1], DeviceStatus.Down));
        // Equipamento 0 caiu há 1 min (dentro da janela); equipamento 1 há 3 min (fora da janela de 2 min).
        await UpdateAsync(async db =>
        {
            foreach (var i in await db.SlaIncidents.Where(i => i.TenantId == w.Tenant).ToListAsync())
                i.StartedAt = i.StartedAt.AddSeconds(i.DeviceId == w.Devices[0] ? -60 : -180);
        });
        await IngestAsync(w.Tenant, (w.Gateway, DeviceStatus.Down));

        var all = await IncidentsAsync(w.Tenant);
        Assert.Equal(3, all.Count);
        var d0 = all.Single(i => i.DeviceId == w.Devices[0]);
        Assert.Equal(SlaIncidentState.Absorbed, d0.State);
        Assert.NotNull(d0.EndedAt);
        Assert.Equal(SlaIncidentState.Open, all.Single(i => i.DeviceId == w.Devices[1]).State);
        Assert.Equal(SlaIncidentState.Open, all.Single(i => i.DeviceId == w.Gateway).State);
    }

    [Fact]
    public async Task Device_still_down_after_link_returns_gets_own_incident()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(2);
        await IngestAsync(w.Tenant, (w.Gateway, DeviceStatus.Down), (w.Devices[0], DeviceStatus.Down), (w.Devices[1], DeviceStatus.Down));
        var before = DateTimeOffset.UtcNow;
        // Link volta; equipamento 0 continua fora (sem mudança), equipamento 1 volta junto.
        await IngestAsync(w.Tenant, (w.Gateway, DeviceStatus.Up), (w.Devices[1], DeviceStatus.Up));

        var all = await IncidentsAsync(w.Tenant);
        Assert.Equal(2, all.Count);
        Assert.Equal(SlaIncidentState.Resolved, all.Single(i => i.DeviceId == w.Gateway).State);
        var own = all.Single(i => i.DeviceId == w.Devices[0]);
        Assert.Equal(SlaIncidentState.Open, own.State);
        Assert.Equal(SlaLevel.High, own.Level);
        Assert.Equal(SlaCause.Ti, own.Cause);
        Assert.Equal(480, own.TargetMinutes);
        Assert.True(own.StartedAt >= before.AddSeconds(-1));
    }

    [Fact]
    public async Task Degraded_gateway_does_not_absorb()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(1);
        await IngestAsync(w.Tenant, (w.Gateway, DeviceStatus.Degraded), (w.Devices[0], DeviceStatus.Down));
        var all = await IncidentsAsync(w.Tenant);
        Assert.Equal(2, all.Count);
        Assert.All(all, i => Assert.Equal(SlaIncidentState.Open, i.State));
        Assert.Equal(SlaLevel.Warning, all.Single(i => i.DeviceId == w.Gateway).Level);
    }

    [Fact]
    public async Task Degraded_then_down_is_one_escalated_incident()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(1);
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Degraded));
        var first = Assert.Single(await IncidentsAsync(w.Tenant));
        Assert.Equal(SlaLevel.Warning, first.Level);
        Assert.Equal(1440, first.TargetMinutes);
        Assert.Null(first.EscalatedAt);

        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down));
        var inc = Assert.Single(await IncidentsAsync(w.Tenant));
        Assert.Equal(first.Id, inc.Id);
        Assert.Equal(SlaLevel.High, inc.Level);
        Assert.NotNull(inc.EscalatedAt);
        Assert.Equal(480, inc.EscalatedTargetMinutes);
        Assert.Equal(1440, inc.TargetMinutes);
        Assert.Equal(SlaCause.Ti, inc.Cause);

        // Voltar a Degraded não rebaixa.
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Degraded));
        Assert.Equal(SlaLevel.High, Assert.Single(await IncidentsAsync(w.Tenant)).Level);
    }

    [Fact]
    public async Task Critical_device_down_is_critical()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(1, criticalFirst: true);
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down));
        var inc = Assert.Single(await IncidentsAsync(w.Tenant));
        Assert.Equal(SlaLevel.Critical, inc.Level);
        Assert.Equal(SlaCause.Ti, inc.Cause);
    }

    [Fact]
    public async Task Unknown_keeps_incident_open()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(1);
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down));
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Unknown));
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Unreachable));
        var inc = Assert.Single(await IncidentsAsync(w.Tenant));
        Assert.Equal(SlaIncidentState.Open, inc.State);
        Assert.Null(inc.EndedAt);
    }

    [Fact]
    public async Task Up_resolves()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(1);
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down));
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Up));
        var inc = Assert.Single(await IncidentsAsync(w.Tenant));
        Assert.Equal(SlaIncidentState.Resolved, inc.State);
        Assert.NotNull(inc.EndedAt);
        Assert.True(inc.EndedAt >= inc.StartedAt);
    }

    [Fact]
    public async Task Disabled_or_unmonitored_devices_get_no_incident()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(2);
        await UpdateAsync(async db =>
        {
            (await db.Devices.SingleAsync(d => d.Id == w.Devices[0])).Enabled = false;
            (await db.Tenants.SingleAsync(t => t.Id == w.Tenant)).DisabledCategories = [nameof(DeviceCategory.Firewall)];
        });
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down), (w.Gateway, DeviceStatus.Down));
        Assert.Empty(await IncidentsAsync(w.Tenant));
    }

    [Fact]
    public async Task Targets_frozen_when_settings_change()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(2);
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down));
        Assert.Equal(480, Assert.Single(await IncidentsAsync(w.Tenant)).TargetMinutes);

        await UpdateAsync(async db =>
        {
            var s = await db.SlaSettings.SingleAsync(x => x.TenantId == w.Tenant);
            s.HighMinutes = 60;
            s.BusinessHoursOnly = true;
        });
        await IngestAsync(w.Tenant, (w.Devices[1], DeviceStatus.Down));

        var all = await IncidentsAsync(w.Tenant);
        var old = all.Single(i => i.DeviceId == w.Devices[0]);
        Assert.Equal(480, old.TargetMinutes);
        Assert.Equal(SlaCalendar.Default.Serialize(), old.Calendar);
        var fresh = all.Single(i => i.DeviceId == w.Devices[1]);
        Assert.Equal(60, fresh.TargetMinutes);
        Assert.Contains("08:00-18:00", fresh.Calendar);
    }

    [Fact]
    public async Task Tracker_scopes_by_tenant()
    {
        if (fx.ConnectionString is null) return;
        var a = await SeedAsync(1);
        var b = await SeedAsync(1);
        await IngestAsync(a.Tenant, (a.Gateway, DeviceStatus.Down));
        // Agente de A tentando mexer em equipamento de B: ignorado.
        await IngestAsync(a.Tenant, (b.Devices[0], DeviceStatus.Down));

        Assert.Single(await IncidentsAsync(a.Tenant));
        Assert.Empty(await IncidentsAsync(b.Tenant));
        using var scope = fx.Services!.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDb>().SlaSettings.AnyAsync(s => s.TenantId == b.Tenant));
    }

    // ---- Intervalos sem monitoramento ----

    private async Task<(Guid Tenant, Guid A1, Guid A2)> SeedAgentsAsync(int agents = 2)
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "Gap " + Guid.NewGuid().ToString("N")[..6] };
        var list = Enumerable.Range(0, agents).Select(i => new NetMap.Server.Data.Agent
        {
            TenantId = t.Id, Name = $"ag {i}", KeyHash = Guid.NewGuid().ToString("N"), LastSeen = DateTimeOffset.UtcNow,
        }).ToList();
        db.Add(t);
        db.AddRange(list);
        await db.SaveChangesAsync();
        return (t.Id, list[0].Id, agents > 1 ? list[1].Id : Guid.Empty);
    }

    private async Task SetOfflineAsync(Guid agent, bool offline) =>
        await UpdateAsync(async db => (await db.Agents.SingleAsync(a => a.Id == agent)).MarkedOffline = offline);

    private async Task<List<MonitoringGap>> GapsAsync(Guid tenant)
    {
        using var scope = fx.Services!.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDb>().MonitoringGaps.AsNoTracking()
            .Where(g => g.TenantId == tenant).OrderBy(g => g.Id).ToListAsync();
    }

    private async Task OpenAsync(Guid tenant, DateTimeOffset at)
    {
        using var scope = fx.Services!.CreateScope();
        await MonitoringGapRecorder.OpenIfNeededAsync(scope.ServiceProvider.GetRequiredService<AppDb>(), tenant, at, default);
    }

    private async Task CloseAsync(Guid tenant, DateTimeOffset at)
    {
        using var scope = fx.Services!.CreateScope();
        await MonitoringGapRecorder.CloseAsync(scope.ServiceProvider.GetRequiredService<AppDb>(), tenant, at, default);
    }

    [Fact]
    public async Task Gap_opens_once_per_tenant_and_closes_on_return()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAgentsAsync();
        var other = await SeedAgentsAsync(1);
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-10);

        // Um dos dois cai: o outro ainda monitora, sem intervalo.
        await SetOfflineAsync(w.A1, true);
        await OpenAsync(w.Tenant, t0);
        Assert.Empty(await GapsAsync(w.Tenant));

        // Os dois caem: um único intervalo (chamar de novo não duplica).
        await SetOfflineAsync(w.A2, true);
        await OpenAsync(w.Tenant, t0);
        await OpenAsync(w.Tenant, t0.AddSeconds(5));
        var gap = Assert.Single(await GapsAsync(w.Tenant));
        Assert.Equal(t0.ToUnixTimeMilliseconds(), gap.StartedAt.ToUnixTimeMilliseconds());
        Assert.Null(gap.EndedAt);

        // Outra empresa não é afetada.
        Assert.Empty(await GapsAsync(other.Tenant));
        await CloseAsync(other.Tenant, DateTimeOffset.UtcNow);
        Assert.Single(await GapsAsync(w.Tenant), g => g.EndedAt == null);

        // Um agente volta: intervalo fechado.
        await SetOfflineAsync(w.A1, false);
        var t1 = DateTimeOffset.UtcNow;
        await CloseAsync(w.Tenant, t1);
        gap = Assert.Single(await GapsAsync(w.Tenant));
        Assert.Equal(t1.ToUnixTimeMilliseconds(), gap.EndedAt!.Value.ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task Gap_not_opened_for_tenant_without_agents()
    {
        if (fx.ConnectionString is null) return;
        var tenant = Guid.NewGuid();
        await OpenAsync(tenant, DateTimeOffset.UtcNow);
        Assert.Empty(await GapsAsync(tenant));
    }

    private async Task ReconcileAsync()
    {
        using var scope = fx.Services!.CreateScope();
        await MonitoringGapRecorder.ReconcileAsync(scope.ServiceProvider.GetRequiredService<AppDb>(), DateTimeOffset.UtcNow, default);
    }

    [Fact]
    public async Task Reconcile_opens_gap_for_tenant_with_all_agents_offline()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAgentsAsync();
        var ok = await SeedAgentsAsync(1);
        var seen = DateTimeOffset.UtcNow.AddMinutes(-5);
        await UpdateAsync(async db =>
        {
            foreach (var a in await db.Agents.Where(a => a.TenantId == w.Tenant).ToListAsync())
            { a.MarkedOffline = true; a.LastSeen = a.Id == w.A2 ? seen : seen.AddMinutes(-3); }
        });
        await ReconcileAsync();
        await ReconcileAsync();

        var gap = Assert.Single(await GapsAsync(w.Tenant));
        Assert.Equal(seen.ToUnixTimeMilliseconds(), gap.StartedAt.ToUnixTimeMilliseconds());
        Assert.Null(gap.EndedAt);
        Assert.Empty(await GapsAsync(ok.Tenant));
    }

    [Fact]
    public async Task Reconcile_closes_stale_open_gap_when_agent_is_online()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAgentsAsync();
        var other = await SeedAgentsAsync(1);
        var start = DateTimeOffset.UtcNow.AddMinutes(-20);
        await UpdateAsync(async db =>
        {
            db.Add(new MonitoringGap { TenantId = w.Tenant, StartedAt = start });
            db.Add(new MonitoringGap { TenantId = other.Tenant, StartedAt = start });
            (await db.Agents.SingleAsync(a => a.Id == w.A2)).MarkedOffline = true;
            (await db.Agents.SingleAsync(a => a.Id == other.A1)).MarkedOffline = true;
        });
        await ReconcileAsync();

        Assert.NotNull(Assert.Single(await GapsAsync(w.Tenant)).EndedAt);
        // Outra empresa segue sem agente online: seu intervalo continua aberto.
        Assert.Null(Assert.Single(await GapsAsync(other.Tenant)).EndedAt);
    }
}

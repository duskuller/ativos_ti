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

    /// <summary>
    /// Filial com link e equipamentos. <paramref name="known"/> = já observados (estado Up gravado): a primeira
    /// observação de um equipamento nunca abre incidente, então os testes de transição partem de equipamentos conhecidos.
    /// </summary>
    private async Task<World> SeedAsync(int devices = 1, bool criticalFirst = false, bool known = true)
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "SLA " + Guid.NewGuid().ToString("N")[..6] };
        var site = new Site { TenantId = t.Id, Name = "Filial" };
        var gw = new Device { TenantId = t.Id, SiteId = site.Id, Name = "FW", Ip = "10.1.0.1", Category = DeviceCategory.Firewall };
        gw.IsLink = true;
        var list = Enumerable.Range(0, devices).Select(i => new Device
        {
            TenantId = t.Id, SiteId = site.Id, Name = $"PC {i}", Ip = $"10.1.0.{10 + i}",
            Category = DeviceCategory.Desktop, IsCritical = criticalFirst && i == 0,
        }).ToList();
        db.AddRange(t, site, gw);
        db.AddRange(list);
        if (known)
            foreach (var d in list.Append(gw))
                db.Add(new DeviceState { DeviceId = d.Id, TenantId = t.Id, Status = DeviceStatus.Up, Since = DateTimeOffset.UtcNow.AddDays(-1), LastUpdate = DateTimeOffset.UtcNow });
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
    public async Task May_be_off_device_down_opens_no_incident()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(2);
        await UpdateAsync(async db => (await db.Devices.SingleAsync(d => d.Id == w.Devices[0])).MayBeOff = true);
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down), (w.Devices[1], DeviceStatus.Down));

        var inc = Assert.Single(await IncidentsAsync(w.Tenant));
        Assert.Equal(w.Devices[1], inc.DeviceId); // só o equipamento normal abre incidente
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

    // ---- Correções da revisão geral ----

    private async Task ShiftStartAsync(Guid tenant, Guid device, TimeSpan by) => await UpdateAsync(async db =>
    {
        foreach (var i in await db.SlaIncidents.Where(i => i.TenantId == tenant && i.DeviceId == device).ToListAsync())
            i.StartedAt = i.StartedAt.Add(by);
    });

    [Fact]
    public async Task First_observation_never_opens_incident()
    {
        if (fx.ConnectionString is null) return;
        // Equipamentos nunca vistos (sem estado gravado): o primeiro relatório já vem com problema → problema anterior
        // ao monitoramento, não é incidente. Uma queda depois disso, sim.
        var w = await SeedAsync(2, known: false);
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down), (w.Devices[1], DeviceStatus.Degraded), (w.Gateway, DeviceStatus.Up));
        Assert.Empty(await IncidentsAsync(w.Tenant));

        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Up));
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down));
        var inc = Assert.Single(await IncidentsAsync(w.Tenant));
        Assert.Equal(w.Devices[0], inc.DeviceId);
    }

    [Fact]
    public async Task No_escalation_while_site_link_is_down()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(1);
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Degraded));
        await ShiftStartAsync(w.Tenant, w.Devices[0], TimeSpan.FromMinutes(-30)); // fora da janela de absorção
        await IngestAsync(w.Tenant, (w.Gateway, DeviceStatus.Down));
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down));

        var dev = (await IncidentsAsync(w.Tenant)).Single(i => i.DeviceId == w.Devices[0]);
        Assert.Equal(SlaIncidentState.Open, dev.State);
        Assert.Equal(SlaLevel.Warning, dev.Level);       // queda por causa do link não vira "Alto" da TI
        Assert.Null(dev.EscalatedAt);
        Assert.Null(dev.EscalatedTargetMinutes);
    }

    [Fact]
    public async Task Device_back_within_two_minutes_of_link_return_is_absorbed()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(2);
        await IngestAsync(w.Tenant, (w.Gateway, DeviceStatus.Down), (w.Devices[0], DeviceStatus.Down), (w.Devices[1], DeviceStatus.Down));
        await IngestAsync(w.Tenant, (w.Gateway, DeviceStatus.Up)); // os dois continuam fora: incidentes da volta do link
        var opened = (await IncidentsAsync(w.Tenant)).Where(i => i.DeviceId != w.Gateway).ToList();
        Assert.Equal(2, opened.Count);
        Assert.All(opened, i => Assert.True(i.OpenedByLinkReturn));

        // Equipamento 1 só volta depois de 3 min: incidente de verdade (resolvido). Equipamento 0 volta logo: absorvido.
        await ShiftStartAsync(w.Tenant, w.Devices[1], TimeSpan.FromMinutes(-3));
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Up), (w.Devices[1], DeviceStatus.Up));

        var all = await IncidentsAsync(w.Tenant);
        Assert.Equal(SlaIncidentState.Absorbed, all.Single(i => i.DeviceId == w.Devices[0]).State);
        Assert.Equal(SlaIncidentState.Resolved, all.Single(i => i.DeviceId == w.Devices[1]).State);

        // Queda comum (não aberta pela volta do link) que volta em segundos continua sendo resolvida.
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down));
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Up));
        var last = (await IncidentsAsync(w.Tenant)).Last();
        Assert.False(last.OpenedByLinkReturn);
        Assert.Equal(SlaIncidentState.Resolved, last.State);
    }

    [Fact]
    public async Task Unmonitored_gateway_stored_down_does_not_silence_branch()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(2);
        // Link ficou gravado como Down e depois foi desativado (o agente para de verificá-lo).
        await IngestAsync(w.Tenant, (w.Gateway, DeviceStatus.Down));
        await UpdateAsync(async db => (await db.Devices.SingleAsync(d => d.Id == w.Gateway)).Enabled = false);
        await IngestAsync(w.Tenant, (w.Devices[0], DeviceStatus.Down));
        Assert.Contains(await IncidentsAsync(w.Tenant), i => i.DeviceId == w.Devices[0] && i.State == SlaIncidentState.Open);

        // Fora do escopo ("O que monitorar"), mesmo com incidente ainda aberto, a queda do link não absorve quem caiu logo antes.
        await UpdateAsync(async db => (await db.Devices.SingleAsync(d => d.Id == w.Gateway)).Enabled = true);
        await IngestAsync(w.Tenant, (w.Gateway, DeviceStatus.Up));
        await IngestAsync(w.Tenant, (w.Gateway, DeviceStatus.Degraded));
        await IngestAsync(w.Tenant, (w.Devices[1], DeviceStatus.Down));
        await UpdateAsync(async db =>
            (await db.Tenants.SingleAsync(t => t.Id == w.Tenant)).DisabledCategories = [nameof(DeviceCategory.Firewall)]);
        await IngestAsync(w.Tenant, (w.Gateway, DeviceStatus.Down));
        var d1 = (await IncidentsAsync(w.Tenant)).Single(i => i.DeviceId == w.Devices[1]);
        Assert.Equal(SlaIncidentState.Open, d1.State);
    }

    [Fact]
    public async Task Cancel_orphans_persists_and_reenabling_does_not_resurrect()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(4);
        var other = await SeedAsync(1);
        await IngestAsync(w.Tenant, w.Devices.Select(d => (d, DeviceStatus.Down)).ToArray());
        await IngestAsync(other.Tenant, (other.Devices[0], DeviceStatus.Down));
        await UpdateAsync(async db =>
        {
            db.Devices.Remove(await db.Devices.SingleAsync(d => d.Id == w.Devices[0]));             // excluído
            (await db.Devices.SingleAsync(d => d.Id == w.Devices[1])).Enabled = false;              // desativado
            var g = new DeviceGroup { TenantId = w.Tenant, Name = "Fora", Monitored = false };
            db.Add(g);
            (await db.Devices.SingleAsync(d => d.Id == w.Devices[2])).GroupId = g.Id;               // grupo não monitorado
            (await db.Devices.SingleAsync(d => d.Id == other.Devices[0])).Enabled = false;          // outra empresa
        });

        var at = DateTimeOffset.UtcNow;
        using (var scope = fx.Services!.CreateScope())
            Assert.Equal(3, await SlaCancellation.CancelOrphansAsync(scope.ServiceProvider.GetRequiredService<AppDb>(), w.Tenant, at));

        var all = await IncidentsAsync(w.Tenant);
        foreach (var id in w.Devices.Take(3))
        {
            var i = all.Single(x => x.DeviceId == id);
            Assert.Equal(SlaIncidentState.Canceled, i.State);
            Assert.Equal(at.ToUnixTimeMilliseconds(), i.EndedAt!.Value.ToUnixTimeMilliseconds());
        }
        Assert.Equal(SlaIncidentState.Open, all.Single(x => x.DeviceId == w.Devices[3]).State);
        // Só a empresa pedida: a outra continua aberta até a conciliação dela.
        Assert.Equal(SlaIncidentState.Open, Assert.Single(await IncidentsAsync(other.Tenant)).State);

        // Reativar e o equipamento voltar a responder não ressuscita nem cria nada.
        await UpdateAsync(async db => (await db.Devices.SingleAsync(d => d.Id == w.Devices[1])).Enabled = true);
        await IngestAsync(w.Tenant, (w.Devices[1], DeviceStatus.Up));
        var after = (await IncidentsAsync(w.Tenant)).Where(x => x.DeviceId == w.Devices[1]).ToList();
        Assert.Equal(SlaIncidentState.Canceled, Assert.Single(after).State);
    }

    [Fact]
    public async Task Watchdog_reconcile_cancels_orphans_of_every_tenant()
    {
        if (fx.ConnectionString is null) return;
        var a = await SeedAsync(1);
        var b = await SeedAsync(1);
        await IngestAsync(a.Tenant, (a.Devices[0], DeviceStatus.Down));
        await IngestAsync(b.Tenant, (b.Devices[0], DeviceStatus.Down));
        await UpdateAsync(async db =>
        {
            (await db.Tenants.SingleAsync(t => t.Id == a.Tenant)).DisabledCategories = [nameof(DeviceCategory.Desktop)];
        });
        using (var scope = fx.Services!.CreateScope())
            await SlaCancellation.ReconcileAsync(scope.ServiceProvider.GetRequiredService<AppDb>(), DateTimeOffset.UtcNow, default);

        Assert.Equal(SlaIncidentState.Canceled, Assert.Single(await IncidentsAsync(a.Tenant)).State);
        Assert.Equal(SlaIncidentState.Open, Assert.Single(await IncidentsAsync(b.Tenant)).State);
    }

    // ---- Vários links por filial (principal + backup) ----

    private sealed record LinksWorld(Guid Tenant, Guid Site, Guid Primary, Guid Backup, Guid Vivo, Guid Claro, List<Guid> Printers);

    /// <summary>Filial com link principal (Vivo, L1) e backup (Claro, L2), mais impressoras; tudo já observado (Up).</summary>
    private async Task<LinksWorld> SeedTwoLinksAsync(int printers = 1)
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "SLA2 " + Guid.NewGuid().ToString("N")[..6] };
        var site = new Site { TenantId = t.Id, Name = "Filial" };
        var vivo = new LinkProvider { TenantId = t.Id, Name = "Vivo" };
        var claro = new LinkProvider { TenantId = t.Id, Name = "Claro" };
        var l1 = new Device
        {
            TenantId = t.Id, SiteId = site.Id, Name = "L1", Ip = "10.2.0.1", Category = DeviceCategory.Firewall,
            IsLink = true, LinkRole = LinkRole.Primary, LinkProviderId = vivo.Id, CircuitId = "VIVO-1",
        };
        var l2 = new Device
        {
            TenantId = t.Id, SiteId = site.Id, Name = "L2", Ip = "10.2.0.2", Category = DeviceCategory.Firewall,
            IsLink = true, LinkRole = LinkRole.Backup, LinkProviderId = claro.Id, CircuitId = "CLARO-9",
        };
        var list = Enumerable.Range(0, printers).Select(i => new Device
        {
            TenantId = t.Id, SiteId = site.Id, Name = $"Impressora {i}", Ip = $"10.2.0.{10 + i}", Category = DeviceCategory.Printer,
        }).ToList();
        db.AddRange(t, site, vivo, claro, l1, l2);
        db.AddRange(list);
        foreach (var d in list.Append(l1).Append(l2))
            db.Add(new DeviceState { DeviceId = d.Id, TenantId = t.Id, Status = DeviceStatus.Up, Since = DateTimeOffset.UtcNow.AddDays(-1), LastUpdate = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        return new LinksWorld(t.Id, site.Id, l1.Id, l2.Id, vivo.Id, claro.Id, list.Select(d => d.Id).ToList());
    }

    [Fact]
    public async Task Backup_down_with_primary_up_opens_high_operadora()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedTwoLinksAsync();
        await IngestAsync(w.Tenant, (w.Backup, DeviceStatus.Down));

        var inc = Assert.Single(await IncidentsAsync(w.Tenant));
        Assert.Equal(w.Backup, inc.DeviceId);
        Assert.Equal(SlaLevel.High, inc.Level);
        Assert.Equal(480, inc.TargetMinutes);
        Assert.Equal(SlaCause.Operadora, inc.Cause);
        Assert.Equal(w.Claro, inc.LinkProviderId);
        Assert.Equal("CLARO-9", inc.CircuitId);
        Assert.Equal(LinkRole.Backup, inc.LinkRole);
    }

    [Fact]
    public async Task Primary_down_with_backup_up_opens_critical_and_does_not_absorb()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedTwoLinksAsync();
        await IngestAsync(w.Tenant, (w.Printers[0], DeviceStatus.Down));
        await ShiftStartAsync(w.Tenant, w.Printers[0], TimeSpan.FromMinutes(-1));
        await IngestAsync(w.Tenant, (w.Primary, DeviceStatus.Down));

        var all = await IncidentsAsync(w.Tenant);
        var link = all.Single(i => i.DeviceId == w.Primary);
        Assert.Equal(SlaLevel.Critical, link.Level);
        Assert.Equal(SlaCause.Operadora, link.Cause);
        Assert.Equal(w.Vivo, link.LinkProviderId);
        Assert.Equal("VIVO-1", link.CircuitId);
        Assert.Equal(LinkRole.Primary, link.LinkRole);
        Assert.Equal(SlaIncidentState.Open, all.Single(i => i.DeviceId == w.Printers[0]).State); // só absorve com todos fora
    }

    [Fact]
    public async Task Second_link_down_absorbs_and_blocks_escalation()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedTwoLinksAsync(3);
        // Impressora 0: Degraded há 30 min (fora da janela). Impressora 1: Down há 1 min (dentro da janela).
        await IngestAsync(w.Tenant, (w.Printers[0], DeviceStatus.Degraded), (w.Printers[1], DeviceStatus.Down));
        await ShiftStartAsync(w.Tenant, w.Printers[0], TimeSpan.FromMinutes(-30));
        await ShiftStartAsync(w.Tenant, w.Printers[1], TimeSpan.FromMinutes(-1));

        await IngestAsync(w.Tenant, (w.Primary, DeviceStatus.Down));
        Assert.Equal(SlaIncidentState.Open, (await IncidentsAsync(w.Tenant)).Single(i => i.DeviceId == w.Printers[1]).State);

        await IngestAsync(w.Tenant, (w.Backup, DeviceStatus.Down));
        var all = await IncidentsAsync(w.Tenant);
        Assert.Equal(SlaIncidentState.Absorbed, all.Single(i => i.DeviceId == w.Printers[1]).State);
        Assert.Equal(SlaIncidentState.Open, all.Single(i => i.DeviceId == w.Printers[0]).State);
        // Incidentes de link nunca são absorvidos; o backup caiu por último, sem outro link no ar: Crítico.
        Assert.Equal(SlaIncidentState.Open, all.Single(i => i.DeviceId == w.Primary).State);
        var backup = all.Single(i => i.DeviceId == w.Backup);
        Assert.Equal(SlaIncidentState.Open, backup.State);
        Assert.Equal(SlaLevel.Critical, backup.Level);

        // Com a filial sem nenhum link: piora não escala e queda nova não abre incidente.
        await IngestAsync(w.Tenant, (w.Printers[0], DeviceStatus.Down), (w.Printers[2], DeviceStatus.Down));
        all = await IncidentsAsync(w.Tenant);
        var p0 = all.Single(i => i.DeviceId == w.Printers[0]);
        Assert.Equal(SlaLevel.Warning, p0.Level);
        Assert.Null(p0.EscalatedAt);
        Assert.DoesNotContain(all, i => i.DeviceId == w.Printers[2]);
    }

    [Fact]
    public async Task Last_link_return_opens_link_return_incidents()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedTwoLinksAsync();
        await IngestAsync(w.Tenant, (w.Primary, DeviceStatus.Down), (w.Backup, DeviceStatus.Down), (w.Printers[0], DeviceStatus.Down));
        Assert.DoesNotContain(await IncidentsAsync(w.Tenant), i => i.DeviceId == w.Printers[0]);

        await IngestAsync(w.Tenant, (w.Primary, DeviceStatus.Up));
        var all = await IncidentsAsync(w.Tenant);
        Assert.Equal(SlaIncidentState.Resolved, all.Single(i => i.DeviceId == w.Primary).State);
        Assert.Equal(SlaIncidentState.Open, all.Single(i => i.DeviceId == w.Backup).State);
        var printer = all.Single(i => i.DeviceId == w.Printers[0]);
        Assert.Equal(SlaIncidentState.Open, printer.State);
        Assert.True(printer.OpenedByLinkReturn);
        Assert.Equal(SlaCause.Ti, printer.Cause);
        Assert.Null(printer.LinkRole);
        Assert.Null(printer.LinkProviderId);

        // A volta do segundo link não abre nada novo (a filial já tinha link).
        await IngestAsync(w.Tenant, (w.Backup, DeviceStatus.Up));
        all = await IncidentsAsync(w.Tenant);
        Assert.Single(all, i => i.DeviceId == w.Printers[0]);
        Assert.Equal(SlaIncidentState.Resolved, all.Single(i => i.DeviceId == w.Backup).State);
    }

    [Fact]
    public async Task Both_links_down_same_batch_second_is_critical()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedTwoLinksAsync();
        await IngestAsync(w.Tenant, (w.Backup, DeviceStatus.Down), (w.Primary, DeviceStatus.Down));
        var all = await IncidentsAsync(w.Tenant);
        Assert.Equal(2, all.Count);
        Assert.All(all, i => Assert.Equal(SlaLevel.Critical, i.Level));
        Assert.All(all, i => Assert.Equal(SlaCause.Operadora, i.Cause));
    }

    [Fact]
    public async Task Backup_degraded_then_down_escalates_to_high_with_primary_up()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedTwoLinksAsync();
        await IngestAsync(w.Tenant, (w.Backup, DeviceStatus.Degraded));
        Assert.Equal(SlaLevel.Warning, Assert.Single(await IncidentsAsync(w.Tenant)).Level);
        await IngestAsync(w.Tenant, (w.Backup, DeviceStatus.Down));
        var inc = Assert.Single(await IncidentsAsync(w.Tenant));
        Assert.Equal(SlaLevel.High, inc.Level);
        Assert.Equal(480, inc.EscalatedTargetMinutes);
    }

    [Fact]
    public async Task Disabled_link_stored_down_neither_silences_nor_counts_as_up()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedTwoLinksAsync(2);
        // Principal ficou gravado Down e foi desativado: não silencia a filial (backup no ar).
        await IngestAsync(w.Tenant, (w.Primary, DeviceStatus.Down));
        await UpdateAsync(async db => (await db.Devices.SingleAsync(d => d.Id == w.Primary)).Enabled = false);
        await IngestAsync(w.Tenant, (w.Printers[0], DeviceStatus.Down));
        Assert.Contains(await IncidentsAsync(w.Tenant), i => i.DeviceId == w.Printers[0] && i.State == SlaIncidentState.Open);

        // Backup cai: é o único link monitorado → filial sem link: backup Crítico e absorve a impressora recém-caída.
        await IngestAsync(w.Tenant, (w.Backup, DeviceStatus.Down));
        var all = await IncidentsAsync(w.Tenant);
        Assert.Equal(SlaLevel.Critical, all.Single(i => i.DeviceId == w.Backup).Level);
        Assert.Equal(SlaIncidentState.Absorbed, all.Single(i => i.DeviceId == w.Printers[0]).State);
        await IngestAsync(w.Tenant, (w.Printers[1], DeviceStatus.Down));
        Assert.DoesNotContain(await IncidentsAsync(w.Tenant), i => i.DeviceId == w.Printers[1]);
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

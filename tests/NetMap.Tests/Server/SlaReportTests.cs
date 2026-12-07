using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Endpoints;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

/// <summary>Relatório de SLA por período (contagem única, cancelados, TI × Operadora, empresa, disponibilidade).</summary>
public class SlaReportTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    // Fortaleza = UTC-3, sem horário de verão.
    // Gravado em UTC (o Npgsql exige offset 0 em timestamptz).
    private static DateTimeOffset Local(int y, int mo, int d, int h, int mi = 0) => new DateTimeOffset(y, mo, d, h, mi, 0, TimeSpan.FromHours(-3)).ToUniversalTime();
    private static readonly string Cal24x7 = SlaCalendar.Default.Serialize();
    private static readonly DateTimeOffset Now = Local(2026, 12, 3, 12);

    private sealed record World(Guid Tenant, Guid Site, Guid Gateway, Guid Pc, Guid Printer);

    /// <summary><paramref name="monitoredSince"/> = primeira evidência de monitoramento (estado gravado do link).</summary>
    private async Task<World> SeedAsync(DateTimeOffset? measuredSince = null, string[]? disabledCategories = null,
        bool agentSeen = true, bool gateway = true, DateTimeOffset? monitoredSince = null)
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var t = new Tenant { Name = "SLA " + Guid.NewGuid().ToString("N")[..6], DisabledCategories = disabledCategories ?? [] };
        var site = new Site { TenantId = t.Id, Name = "Filial Centro", LinkProvider = "Operadora X" };
        var gw = new Device { TenantId = t.Id, SiteId = site.Id, Name = "FW", Ip = "10.1.0.1", Category = DeviceCategory.Firewall };
        var pc = new Device { TenantId = t.Id, SiteId = site.Id, Name = "PC", Ip = "10.1.0.10", Category = DeviceCategory.Desktop };
        var pr = new Device { TenantId = t.Id, SiteId = site.Id, Name = "Impressora", Ip = "10.1.0.20", Category = DeviceCategory.Printer };
        if (gateway) gw.IsLink = true;
        db.AddRange(t, site, gw, pc, pr,
            new NetMap.Server.Data.Agent { TenantId = t.Id, Name = "ag", KeyHash = Guid.NewGuid().ToString("N"), LastSeen = agentSeen ? Local(2026, 10, 1, 8) : null },
            new SlaSettings { TenantId = t.Id, MeasuredSince = measuredSince ?? Local(2026, 10, 15, 9) },
            new DeviceState { DeviceId = gw.Id, TenantId = t.Id, Status = DeviceStatus.Up, Since = monitoredSince ?? Local(2026, 10, 1, 8), LastUpdate = Now });
        await db.SaveChangesAsync();
        return new World(t.Id, site.Id, gw.Id, pc.Id, pr.Id);
    }

    private async Task AddAsync(params object[] rows)
    {
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private static SlaIncident Inc(World w, Guid device, DateTimeOffset start, DateTimeOffset? end, int target,
        SlaCause cause = SlaCause.Ti, SlaLevel level = SlaLevel.High, SlaIncidentState? state = null) => new()
    {
        TenantId = w.Tenant, DeviceId = device, SiteId = w.Site, DeviceName = "Dev", Level = level, Cause = cause,
        StartedAt = start, EndedAt = end, TargetMinutes = target, Calendar = Cal24x7,
        State = state ?? (end is null ? SlaIncidentState.Open : SlaIncidentState.Resolved),
    };

    private async Task<SlaReport> BuildAsync(Guid tenant, DateOnly from, DateOnly to, DateTimeOffset? now = null, Guid? requestTenant = null)
    {
        using var scope = fx.Services!.CreateScope();
        if (requestTenant is { } rt) scope.ServiceProvider.GetRequiredService<TenantContext>().Use(rt);
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        return await new SlaReportBuilder(db).BuildAsync(tenant, from, to, now ?? Now, default);
    }

    private static readonly DateOnly Nov1 = new(2026, 11, 1), Nov30 = new(2026, 11, 30), Dec1 = new(2026, 12, 1), Dec31 = new(2026, 12, 31);

    [Fact]
    public async Task Incident_counts_once_across_month_boundary()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        // Vence 30/11 14:00 (local), resolvido 02/12 → atrasado em novembro.
        var a = Inc(w, w.Pc, Local(2026, 11, 30, 10), Local(2026, 12, 2, 9), 240);
        // Vence 30/11 23:30 local (= 01/12 02:30 UTC): ainda é novembro no fuso da empresa.
        var b = Inc(w, w.Printer, Local(2026, 11, 30, 19, 30), Local(2026, 12, 1, 8), 240);
        await AddAsync(a, b);

        var nov = await BuildAsync(w.Tenant, Nov1, Nov30);
        Assert.Equal(2, nov.Totals.Late);
        Assert.Equal(0, nov.Totals.OnTime);
        Assert.Equal(0.0, nov.Totals.OnTimePercent);
        Assert.Equal(2, nov.Incidents.Count);
        Assert.All(nov.Incidents, i => Assert.Equal(SlaOutcome.Late, i.Outcome));
        Assert.Contains(nov.Incidents, i => i.Id == b.Id && i.DueAt == Local(2026, 11, 30, 23, 30));
        Assert.All(nov.Incidents, i => Assert.Null(i.TargetMinutes)); // encerrados: sem relógio do prazo

        var dec = await BuildAsync(w.Tenant, Dec1, Dec31);
        Assert.Equal(0, dec.Totals.Late);
        Assert.Equal(0, dec.Totals.OnTime);
        Assert.Null(dec.Totals.OnTimePercent);
        Assert.Empty(dec.Incidents);

        // Gráfico: só meses desde o início da medição (15/10), terminando no mês de "até".
        Assert.Equal(["2026-10", "2026-11", "2026-12"], dec.Months.Select(m => m.Month));
        Assert.Equal([null, 0.0, null], dec.Months.Select(m => m.OnTimePercent));
        Assert.Equal(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero), dec.MeasuredSince);
    }

    [Fact]
    public async Task Months_are_at_most_six()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(measuredSince: Local(2025, 1, 1, 0));
        var r = await BuildAsync(w.Tenant, Dec1, new DateOnly(2026, 12, 3));
        Assert.Equal(["2026-07", "2026-08", "2026-09", "2026-10", "2026-11", "2026-12"], r.Months.Select(m => m.Month));
    }

    [Fact]
    public async Task Canceled_and_absorbed_are_excluded()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(disabledCategories: [nameof(DeviceCategory.Printer)]);
        var disabled = new Device { TenantId = w.Tenant, SiteId = w.Site, Name = "Off", Ip = "10.1.0.30", Category = DeviceCategory.Desktop, Enabled = false };
        var start = Local(2026, 12, 1, 8);
        var ok = Inc(w, w.Pc, start, start.AddMinutes(30), 480);
        var recent = Now.AddMinutes(-10); // ainda no prazo quando cancelados
        await AddAsync(disabled,
            ok,
            Inc(w, w.Pc, start, start.AddMinutes(30), 60, state: SlaIncidentState.Canceled), // cancelado no prazo
            Inc(w, w.Pc, start, start.AddDays(1), 60, state: SlaIncidentState.Absorbed),
            Inc(w, Guid.NewGuid(), recent, null, 60),          // equipamento excluído
            Inc(w, disabled.Id, recent, null, 60),             // desativado
            Inc(w, w.Printer, recent, null, 60));              // tipo não monitorado

        // O relatório confia no estado gravado: o cancelamento é gravado (vigia / telas de cadastro).
        using (var scope = fx.Services!.CreateScope())
            Assert.Equal(3, await SlaCancellation.CancelOrphansAsync(scope.ServiceProvider.GetRequiredService<AppDb>(), w.Tenant, Now));

        var r = await BuildAsync(w.Tenant, Dec1, Dec31);
        Assert.Equal(1, r.Totals.OnTime);
        Assert.Equal(0, r.Totals.Late);
        Assert.Equal(100.0, r.Totals.OnTimePercent);
        Assert.Equal(ok.Id, Assert.Single(r.Incidents).Id);
        Assert.Empty(r.Open);
        Assert.Equal(0, r.Totals.OpenCount);
        Assert.Equal(0, r.Totals.OpenLate);
    }

    [Fact]
    public async Task Canceled_after_due_counts_late_in_due_month_and_closed_month_never_changes()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        // Aberto em 30/11 10:00, prazo 4 h → venceu 30/11 14:00 (novembro). Ainda aberto em dezembro.
        var late = Inc(w, w.Pc, Local(2026, 11, 30, 10), null, 240);
        // Aberto agora há pouco, no prazo.
        var fresh = Inc(w, w.Printer, Now.AddMinutes(-10), null, 480);
        await AddAsync(late, fresh);

        var before = await BuildAsync(w.Tenant, Nov1, Nov30);
        Assert.Equal(late.Id, Assert.Single(before.Incidents).Id);
        Assert.Equal(1, before.Totals.Late);

        // Em dezembro alguém exclui os dois equipamentos (tentativa de "limpar" o atraso).
        await using (var scope = fx.Services!.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            await db.Devices.Where(d => d.Id == w.Pc || d.Id == w.Printer).ExecuteDeleteAsync();
            Assert.Equal(2, await SlaCancellation.CancelOrphansAsync(db, w.Tenant, Now));
        }

        // Novembro fechado não muda: o atrasado continua fora do prazo, no mês em que venceu.
        var after = await BuildAsync(w.Tenant, Nov1, Nov30);
        var row = Assert.Single(after.Incidents);
        Assert.Equal(late.Id, row.Id);
        Assert.Equal(SlaOutcome.Late, row.Outcome);
        Assert.Equal(1, after.Totals.Late);
        Assert.Equal(0.0, after.Totals.OnTimePercent);
        Assert.Null(after.Totals.AvgResolutionMinutes); // cancelado não é "resolvido"

        // Dezembro: o cancelado no prazo some; nada aberto.
        var dec = await BuildAsync(w.Tenant, Dec1, Dec31);
        Assert.Empty(dec.Incidents);
        Assert.Empty(dec.Open);
        Assert.Null(dec.Totals.OnTimePercent);
    }

    [Fact]
    public async Task Availability_starts_at_first_monitoring_evidence()
    {
        if (fx.ConnectionString is null) return;
        // Monitoramento começou em 02/12 12:00: 01/12 inteiro e a manhã de 02/12 não contam como "no ar".
        var w = await SeedAsync(monitoredSince: Local(2026, 12, 2, 12));
        await AddAsync(new Outage { TenantId = w.Tenant, DeviceId = w.Gateway, SiteId = w.Site, Status = DeviceStatus.Down,
            StartedAt = Local(2026, 12, 2, 14), EndedAt = Local(2026, 12, 2, 15) });

        var r = await BuildAsync(w.Tenant, Dec1, new DateOnly(2026, 12, 2));
        var expected = SlaRules.AvailabilityPercent(TimeSpan.FromHours(12), TimeSpan.FromHours(1), TimeSpan.Zero);
        Assert.Equal(91.66, expected);
        Assert.Equal(expected, Assert.Single(r.Sites).AvailabilityPercent);
        Assert.Equal(expected, r.Totals.AvailabilityPercent);
        Assert.Equal(expected, Assert.Single(r.Providers).AvailabilityPercent);
        Assert.Equal(Math.Round(12 * 60 * 0.005, 1), Assert.Single(r.Sites).AllowedMinutes);

        // Período inteiro antes do monitoramento: "—", nunca 100%.
        var before = await BuildAsync(w.Tenant, Nov1, Nov30);
        Assert.Null(before.Totals.AvailabilityPercent);
        Assert.Null(Assert.Single(before.Sites).AvailabilityPercent);

        // Uma queda gravada antes do primeiro estado também é evidência (o mais antigo vale).
        await AddAsync(new Outage { TenantId = w.Tenant, DeviceId = w.Gateway, SiteId = w.Site, Status = DeviceStatus.Down,
            StartedAt = Local(2026, 12, 2, 6), EndedAt = Local(2026, 12, 2, 7) });
        var r2 = await BuildAsync(w.Tenant, Dec1, new DateOnly(2026, 12, 2));
        Assert.Equal(SlaRules.AvailabilityPercent(TimeSpan.FromHours(18), TimeSpan.FromHours(2), TimeSpan.Zero), r2.Totals.AvailabilityPercent);
    }

    [Fact]
    public async Task Open_incidents_listed_and_late_open_counted()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var onTime = Inc(w, w.Pc, Now.AddMinutes(-30), null, 240);
        var late = Inc(w, w.Gateway, Now.AddHours(-5), null, 240, SlaCause.Operadora, SlaLevel.Critical);
        await AddAsync(onTime, late);

        var r = await BuildAsync(w.Tenant, Dec1, Dec31);
        Assert.Equal(2, r.Open.Count);
        Assert.Equal(2, r.Totals.OpenCount);
        Assert.Equal(1, r.Totals.OpenLate);
        var row = r.Open.Single(i => i.Id == onTime.Id);
        Assert.Equal(SlaOutcome.OpenOnTime, row.Outcome);
        Assert.Equal(210, row.RemainingMinutes);
        Assert.Equal(30, row.CountedMinutes);
        Assert.Equal(Now.AddMinutes(210), row.DueAt);
        // Uma volta do relógio do prazo = prazo efetivo em minutos contados (no prazo e atrasado).
        Assert.Equal(240, row.TargetMinutes);
        Assert.Equal(240, r.Open.Single(i => i.Id == late.Id).TargetMinutes);
        // Aberto atrasado entra no % (no período em que venceu); aberto no prazo não.
        Assert.Equal(late.Id, Assert.Single(r.Incidents).Id);
        Assert.Equal(1, r.Totals.Late);
        Assert.Equal(0.0, r.Totals.OperadoraPercent);
        Assert.Null(r.Totals.TiPercent);
    }

    [Fact]
    public async Task Report_split_ti_and_operadora()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var s = Local(2026, 12, 1, 8);
        await AddAsync(
            Inc(w, w.Pc, s, s.AddHours(1), 480),                                              // TI no prazo
            Inc(w, w.Printer, s, s.AddHours(30), 1440, level: SlaLevel.Warning),               // TI atrasado
            Inc(w, w.Gateway, s, s.AddHours(6), 240, SlaCause.Operadora, SlaLevel.Critical));  // Operadora atrasado

        var r = await BuildAsync(w.Tenant, Dec1, Dec31);
        Assert.Equal(33.3, r.Totals.OnTimePercent);
        Assert.Equal(50.0, r.Totals.TiPercent);
        Assert.Equal(0.0, r.Totals.OperadoraPercent);
        Assert.Equal(1, r.Totals.OnTime);
        Assert.Equal(2, r.Totals.Late);
        Assert.Equal((60 + 30 * 60 + 6 * 60) / 3.0, r.Totals.AvgResolutionMinutes!.Value, 1);

        var crit = r.ByLevel.Single(l => l.Level == SlaLevel.Critical);
        Assert.Equal((240, 0, 1), (crit.TargetMinutes, crit.OnTime, crit.Late));
        var high = r.ByLevel.Single(l => l.Level == SlaLevel.High);
        Assert.Equal((480, 1, 0), (high.TargetMinutes, high.OnTime, high.Late));
        var warn = r.ByLevel.Single(l => l.Level == SlaLevel.Warning);
        Assert.Equal((1440, 0, 1), (warn.TargetMinutes, warn.OnTime, warn.Late));

        var prov = Assert.Single(r.Providers);
        Assert.Equal("Operadora X", prov.Provider);
        Assert.Equal(1, prov.Late);
    }

    [Fact]
    public async Task Report_is_tenant_scoped()
    {
        if (fx.ConnectionString is null) return;
        var a = await SeedAsync();
        var b = await SeedAsync();
        var s = Local(2026, 12, 1, 8);
        var mine = Inc(a, a.Pc, s, s.AddHours(1), 480);
        await AddAsync(mine, Inc(b, b.Pc, s, s.AddHours(20), 480), Inc(b, b.Pc, Now.AddMinutes(-5), null, 480),
            new MonitoringGap { TenantId = b.Tenant, StartedAt = s, EndedAt = s.AddHours(10) },
            new Outage { TenantId = b.Tenant, DeviceId = b.Gateway, SiteId = b.Site, Status = DeviceStatus.Down, StartedAt = s, EndedAt = s.AddHours(2) });

        // Em segundo plano (sem filtro global) e numa requisição da empresa A, o resultado é só de A.
        foreach (var r in new[] { await BuildAsync(a.Tenant, Dec1, Dec31), await BuildAsync(a.Tenant, Dec1, Dec31, requestTenant: a.Tenant) })
        {
            Assert.Equal(mine.Id, Assert.Single(r.Incidents).Id);
            Assert.Empty(r.Open);
            Assert.Equal(0, r.UnmonitoredHours);
            var site = Assert.Single(r.Sites);
            Assert.Equal(a.Site, site.SiteId);
            Assert.Equal(0, site.DownMinutes);
            Assert.Equal(100, site.AvailabilityPercent);
        }
    }

    [Fact]
    public async Task Report_empty_period_has_null_percent()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var r = await BuildAsync(w.Tenant, Dec1, Dec31);
        Assert.Null(r.Totals.OnTimePercent);
        Assert.Null(r.Totals.TiPercent);
        Assert.Null(r.Totals.OperadoraPercent);
        Assert.Null(r.Totals.AvgResolutionMinutes);
        Assert.Equal(0, r.Totals.OnTime);
        Assert.Equal(0, r.Totals.Late);
        Assert.Empty(r.Incidents);
        Assert.Empty(r.Open);
        Assert.Equal(new DateOnly(2026, 12, 1), r.From);
        Assert.Equal(new DateOnly(2026, 12, 31), r.To);
        Assert.Equal(240, r.Targets.CriticalMinutes);
        Assert.Equal(99.5, r.Targets.AvailabilityTargetPercent);
        Assert.Equal(90, r.Targets.OnTimeTargetPercent); // meta padrão de % no prazo
        // Período inteiro no futuro: nada medido → disponibilidade "—", nunca 100%.
        var future = await BuildAsync(w.Tenant, new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 20));
        Assert.Null(future.Totals.AvailabilityPercent);
        Assert.Null(Assert.Single(future.Sites).AvailabilityPercent);
        Assert.Null(Assert.Single(future.Providers).AvailabilityPercent);
    }

    [Fact]
    public async Task Availability_is_null_without_gateway_sites()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(gateway: false);
        var r = await BuildAsync(w.Tenant, Dec1, new DateOnly(2026, 12, 2));
        Assert.Empty(r.Sites);
        Assert.Empty(r.Providers);
        Assert.Null(r.Totals.AvailabilityPercent);
    }

    [Fact]
    public async Task Availability_is_null_when_no_agent_was_ever_seen()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(agentSeen: false);
        var r = await BuildAsync(w.Tenant, Dec1, new DateOnly(2026, 12, 2));
        Assert.Null(r.Totals.AvailabilityPercent);
        Assert.Null(Assert.Single(r.Sites).AvailabilityPercent);
        Assert.Null(Assert.Single(r.Providers).AvailabilityPercent);
    }

    [Fact]
    public async Task Availability_is_null_when_whole_period_unmonitored()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        await AddAsync(new MonitoringGap { TenantId = w.Tenant, StartedAt = Local(2026, 12, 1, 0), EndedAt = Local(2026, 12, 3, 0) });
        var r = await BuildAsync(w.Tenant, Dec1, new DateOnly(2026, 12, 2));
        Assert.Null(r.Totals.AvailabilityPercent);
        Assert.Null(Assert.Single(r.Sites).AvailabilityPercent);
        Assert.Equal(48, r.UnmonitoredHours);
    }

    [Fact]
    public async Task Invalid_incident_is_skipped_not_500()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var s = Local(2026, 12, 1, 8);
        var bad = Inc(w, w.Pc, s, s.AddHours(1), 60);
        bad.Calendar = "America/Fortaleza|08:00-18:00|"; // horário comercial sem nenhum dia: prazo inalcançável
        var good = Inc(w, w.Printer, s, s.AddHours(1), 480);
        await AddAsync(bad, good);

        var r = await BuildAsync(w.Tenant, Dec1, Dec31);
        Assert.Equal(good.Id, Assert.Single(r.Incidents).Id);
        Assert.Equal(1, r.Totals.OnTime);
    }

    [Fact]
    public async Task Invalid_settings_time_zone_falls_back()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            await db.SlaSettings.Where(x => x.TenantId == w.Tenant).ExecuteUpdateAsync(x => x.SetProperty(p => p.TimeZoneId, "Marte/Base"));
        }
        var r = await BuildAsync(w.Tenant, Dec1, Dec31);
        Assert.Equal(new DateOnly(2026, 12, 1), r.From);
    }

    [Fact]
    public async Task Late_due_is_pushed_by_monitoring_gap()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var s = Local(2026, 12, 1, 10);
        // Prazo 60 min; 30 min sem monitoramento no meio → vence 11:30 (e não 11:00); resolvido 12:00 → atrasado.
        var inc = Inc(w, w.Pc, s, s.AddHours(2), 60);
        await AddAsync(inc, new MonitoringGap { TenantId = w.Tenant, StartedAt = s.AddMinutes(30), EndedAt = s.AddMinutes(60) });

        var r = await BuildAsync(w.Tenant, Dec1, Dec31);
        var row = Assert.Single(r.Incidents);
        Assert.Equal(SlaOutcome.Late, row.Outcome);
        Assert.Equal(s.AddMinutes(90), row.DueAt);
        Assert.Equal(90, row.CountedMinutes);
    }

    [Fact]
    public async Task Availability_excludes_unmonitored_time_and_caps_at_now()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var d = Local(2026, 12, 2, 0);
        await AddAsync(
            // 1 h fora do link + 30 min de queda dentro do período sem monitoramento (não conta).
            new Outage { TenantId = w.Tenant, DeviceId = w.Gateway, SiteId = w.Site, Status = DeviceStatus.Down, StartedAt = d.AddHours(1), EndedAt = d.AddHours(2) },
            new Outage { TenantId = w.Tenant, DeviceId = w.Gateway, SiteId = w.Site, Status = DeviceStatus.Down, StartedAt = d.AddHours(10), EndedAt = d.AddHours(10.5) },
            // Degraded do link e queda de outro equipamento não contam.
            new Outage { TenantId = w.Tenant, DeviceId = w.Gateway, SiteId = w.Site, Status = DeviceStatus.Degraded, StartedAt = d.AddHours(3), EndedAt = d.AddHours(5) },
            new Outage { TenantId = w.Tenant, DeviceId = w.Pc, SiteId = w.Site, Status = DeviceStatus.Down, StartedAt = d.AddHours(3), EndedAt = d.AddHours(5) },
            new MonitoringGap { TenantId = w.Tenant, StartedAt = d.AddHours(9), EndedAt = d.AddHours(11) });

        var day = new DateOnly(2026, 12, 2);
        var r = await BuildAsync(w.Tenant, day, day);
        var site = Assert.Single(r.Sites);
        Assert.Equal(60, site.DownMinutes);
        Assert.Equal(SlaRules.AvailabilityPercent(TimeSpan.FromHours(24), TimeSpan.FromHours(1), TimeSpan.FromHours(2)), site.AvailabilityPercent);
        Assert.Equal(95.45, site.AvailabilityPercent);
        Assert.Equal("Operadora X", site.Provider);
        Assert.Equal(99.5, site.TargetPercent);
        Assert.Equal(Math.Round(22 * 60 * 0.005, 1), site.AllowedMinutes);
        Assert.Equal(2, r.UnmonitoredHours);
        Assert.Equal(95.45, r.Totals.AvailabilityPercent);
        var prov = Assert.Single(r.Providers);
        Assert.Equal((1, 2, 95.45), (prov.Sites, prov.Outages, prov.AvailabilityPercent));
        Assert.Equal(45, prov.AvgRepairMinutes);

        // Período que termina no futuro: só conta até agora (12:00 de 03/12 → 12 h, 1 h fora).
        var today = new DateOnly(2026, 12, 3);
        await AddAsync(new Outage { TenantId = w.Tenant, DeviceId = w.Gateway, SiteId = w.Site, Status = DeviceStatus.Down, StartedAt = Local(2026, 12, 3, 11), EndedAt = null });
        var r2 = await BuildAsync(w.Tenant, today, today);
        Assert.Equal(SlaRules.AvailabilityPercent(TimeSpan.FromHours(12), TimeSpan.FromHours(1), TimeSpan.Zero), Assert.Single(r2.Sites).AvailabilityPercent);
    }

    [Theory]
    [InlineData("2026-12-10", "2026-12-01")]   // de > até
    [InlineData("2026-13-01", "2026-12-31")]   // data malformada
    [InlineData("2026-12-01", "31/12/2026")]
    [InlineData(null, "2026-12-31")]
    [InlineData("2026-01-01", "2027-01-02")]   // 367 dias
    public void Invalid_period_returns_400(string? from, string? to)
    {
        var err = SlaEndpoints.ValidatePeriod(from, to, out _, out _);
        Assert.False(string.IsNullOrWhiteSpace(err));
    }

    [Fact]
    public void Future_start_is_rejected()
    {
        var today = new DateOnly(2026, 12, 3);
        Assert.False(string.IsNullOrWhiteSpace(SlaEndpoints.ValidatePeriod("2026-12-04", "2026-12-31", out _, out _, today)));
        Assert.Null(SlaEndpoints.ValidatePeriod("2026-12-03", "2026-12-31", out _, out _, today)); // até no futuro é permitido
    }

    [Fact]
    public void Valid_period_is_parsed()
    {
        Assert.Null(SlaEndpoints.ValidatePeriod("2026-01-01", "2027-01-01", out var f, out var t)); // 366 dias
        Assert.Equal(new DateOnly(2026, 1, 1), f);
        Assert.Equal(new DateOnly(2027, 1, 1), t);
        Assert.Null(SlaEndpoints.ValidatePeriod("2026-12-03", "2026-12-03", out _, out _));
    }

    private static SlaEndpoints.SlaSettingsDto ValidSettings() => new(
        240, 480, 1440, true, "08:00", "18:00", [1, 2, 3, 4, 5, 6], "America/Fortaleza", 99.5, true, "ti@empresa.com.br; diretoria@empresa.com.br", false);

    public static TheoryData<string> BadSettings() =>
    [
        "critical0", "high43201", "warningNeg", "endBeforeStart", "endEqualsStart", "badTime", "noDays", "dayOutOfRange", "dupDays",
        "tzMars", "tzEmpty", "tzLong", "target89", "target100.1", "targetNaN", "onTime49", "onTime101", "onTimeNaN", "recipientX@", "recipientNoAt", "tooManyRecipients",
        "enabledWithoutRecipients",
    ];

    [Theory]
    [MemberData(nameof(BadSettings))]
    public void Invalid_settings_return_400(string scenario)
    {
        var s = ValidSettings();
        s = scenario switch
        {
            "critical0" => s with { CriticalMinutes = 0 },
            "high43201" => s with { HighMinutes = 43201 },
            "warningNeg" => s with { WarningMinutes = -5 },
            "endBeforeStart" => s with { BusinessStart = "18:00", BusinessEnd = "08:00" },
            "endEqualsStart" => s with { BusinessEnd = "08:00" },
            "badTime" => s with { BusinessStart = "25:00" },
            "noDays" => s with { BusinessDays = [] },
            "dayOutOfRange" => s with { BusinessDays = [1, 7] },
            "dupDays" => s with { BusinessDays = [1, 1] },
            "tzMars" => s with { TimeZoneId = "Marte/Base" },
            "tzEmpty" => s with { TimeZoneId = " " },
            "tzLong" => s with { TimeZoneId = new string('a', 65) },
            "target89" => s with { AvailabilityTargetPercent = 89 },
            "target100.1" => s with { AvailabilityTargetPercent = 100.1 },
            "targetNaN" => s with { AvailabilityTargetPercent = double.NaN },
            "onTime49" => s with { OnTimeTargetPercent = 49 },
            "onTime101" => s with { OnTimeTargetPercent = 101 },
            "onTimeNaN" => s with { OnTimeTargetPercent = double.NaN },
            "recipientX@" => s with { ReportRecipients = "x@" },
            "recipientNoAt" => s with { ReportRecipients = "ti@empresa.com.br, fulano" },
            "tooManyRecipients" => s with { ReportRecipients = string.Join(",", Enumerable.Range(0, 21).Select(i => $"u{i}@x.com")) },
            "enabledWithoutRecipients" => s with { ReportRecipients = "  " },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
        Assert.False(string.IsNullOrWhiteSpace(SlaEndpoints.ValidateSettings(s)));
    }

    [Fact]
    public void Valid_settings_pass()
    {
        Assert.Null(SlaEndpoints.ValidateSettings(ValidSettings()));
        Assert.Null(SlaEndpoints.ValidateSettings(ValidSettings() with { CriticalMinutes = 43200, AvailabilityTargetPercent = 90 }));
        Assert.Null(SlaEndpoints.ValidateSettings(ValidSettings() with { ReportEnabled = false, ReportRecipients = null, AvailabilityTargetPercent = 100 }));
        Assert.Null(SlaEndpoints.ValidateSettings(ValidSettings() with { OnTimeTargetPercent = 50 }));
        Assert.Null(SlaEndpoints.ValidateSettings(ValidSettings() with { OnTimeTargetPercent = 100 }));
        Assert.Null(SlaEndpoints.ValidateSettings(ValidSettings() with { OnTimeTargetPercent = null })); // tela antiga: mantém
        // 24x7: o horário comercial não importa, mesmo com fim antes do início.
        Assert.Null(SlaEndpoints.ValidateSettings(ValidSettings() with { BusinessHoursOnly = false, BusinessStart = "18:00", BusinessEnd = "08:00" }));
    }

    [Fact]
    public async Task Put_settings_keeps_measured_since_and_normalizes_recipients()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var input = ValidSettings() with { ReportRecipients = " ti@empresa.com.br;diretoria@empresa.com.br\n", MeasuredSince = DateTimeOffset.UnixEpoch };
        var saved = await SlaEndpoints.SaveSettingsAsync(db, w.Tenant, input, Now, default);

        Assert.Equal(Local(2026, 10, 15, 9), saved.MeasuredSince);
        Assert.Equal("ti@empresa.com.br, diretoria@empresa.com.br", saved.ReportRecipients);
        var row = await scope.ServiceProvider.GetRequiredService<AppDb>().SlaSettings.AsNoTracking().FirstAsync(x => x.TenantId == w.Tenant);
        Assert.True(row.BusinessHoursOnly);
        Assert.Equal(Local(2026, 10, 15, 9), row.MeasuredSince);
    }

    [Fact]
    public void On_time_target_defaults_to_90()
    {
        Assert.Equal(90, new SlaSettings().OnTimeTargetPercent);
        Assert.Equal(90, new SlaTargetsDto(240, 480, 1440, false, "08:00", "18:00", [1], "America/Fortaleza", 99.5).OnTimeTargetPercent);
    }

    [Fact]
    public async Task On_time_target_is_saved_kept_when_missing_and_exposed_in_report()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var saved = await SlaEndpoints.SaveSettingsAsync(db, w.Tenant, ValidSettings() with { OnTimeTargetPercent = 85.5 }, Now, default);
            Assert.Equal(85.5, saved.OnTimeTargetPercent);
        }
        Assert.Equal(85.5, (await BuildAsync(w.Tenant, Dec1, Dec31)).Targets.OnTimeTargetPercent);

        // PUT sem o campo (tela antiga em cache) não apaga a meta.
        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var saved = await SlaEndpoints.SaveSettingsAsync(db, w.Tenant, ValidSettings() with { OnTimeTargetPercent = null }, Now, default);
            Assert.Equal(85.5, saved.OnTimeTargetPercent);
        }
        Assert.Equal(85.5, (await BuildAsync(w.Tenant, Dec1, Dec31)).Targets.OnTimeTargetPercent);
    }

    // ---------- Operadoras e vários links por filial ----------
    private sealed record MultiWorld(World W, Guid Vivo, Guid Claro, Guid L2);

    /// <summary>Filial com dois links: FW (Principal, Vivo) e L2 (Backup, Claro).</summary>
    private async Task<MultiWorld> SeedMultiAsync(double? vivoContractHours = null)
    {
        var w = await SeedAsync();
        var vivo = new LinkProvider { TenantId = w.Tenant, Name = "Vivo", SupportPhone = "0800 <15>", ContractNumber = "CT-1&2",
            ContractRepairHours = vivoContractHours };
        var claro = new LinkProvider { TenantId = w.Tenant, Name = "Claro" };
        var l2 = new Device { TenantId = w.Tenant, SiteId = w.Site, Name = "Link 2", Ip = "10.1.0.2", Category = DeviceCategory.Link,
            IsLink = true, LinkRole = LinkRole.Backup, LinkProviderId = claro.Id, CircuitId = "C-2" };
        await AddAsync(vivo, claro, l2);
        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            await db.Devices.Where(d => d.Id == w.Gateway).ExecuteUpdateAsync(x => x
                .SetProperty(d => d.LinkProviderId, vivo.Id).SetProperty(d => d.CircuitId, "C-1"));
        }
        return new MultiWorld(w, vivo.Id, claro.Id, l2.Id);
    }

    private static Outage Down(World w, Guid device, DateTimeOffset start, DateTimeOffset end) => new()
    { TenantId = w.Tenant, DeviceId = device, SiteId = w.Site, Status = DeviceStatus.Down, StartedAt = start, EndedAt = end };

    [Fact]
    public async Task Site_availability_counts_only_when_all_links_down()
    {
        if (fx.ConnectionString is null) return;
        var m = await SeedMultiAsync();
        var w = m.W;
        await AddAsync(Down(w, w.Gateway, Local(2026, 12, 2, 10), Local(2026, 12, 2, 11)),
            Down(w, m.L2, Local(2026, 12, 2, 10, 30), Local(2026, 12, 2, 12)));

        var day = new DateOnly(2026, 12, 2);
        var r = await BuildAsync(w.Tenant, day, day);
        var site = Assert.Single(r.Sites);
        Assert.Equal(30, site.DownMinutes);
        Assert.Equal("Vivo + Claro", site.Provider);
        Assert.Equal(SlaRules.AvailabilityPercent(TimeSpan.FromHours(24), TimeSpan.FromMinutes(30), TimeSpan.Zero), site.AvailabilityPercent);
        Assert.Equal(site.AvailabilityPercent, r.Totals.AvailabilityPercent);

        Assert.Equal(["Claro", "Vivo"], r.Providers.Select(p => p.Provider));
        var vivo = r.Providers.Single(p => p.Provider == "Vivo");
        var claro = r.Providers.Single(p => p.Provider == "Claro");
        Assert.Equal(SlaRules.AvailabilityPercent(TimeSpan.FromHours(24), TimeSpan.FromMinutes(60), TimeSpan.Zero), vivo.AvailabilityPercent);
        Assert.Equal(SlaRules.AvailabilityPercent(TimeSpan.FromHours(24), TimeSpan.FromMinutes(90), TimeSpan.Zero), claro.AvailabilityPercent);
        Assert.Equal((m.Vivo, 1, 1, 1, 60.0), (vivo.ProviderId!.Value, vivo.Sites, vivo.Links, vivo.Outages, vivo.AvgRepairMinutes!.Value));
        Assert.Equal((m.Claro, 1, 1, 1, 90.0), (claro.ProviderId!.Value, claro.Sites, claro.Links, claro.Outages, claro.AvgRepairMinutes!.Value));
        Assert.Equal("0800 <15>", vivo.SupportPhone);
        Assert.Equal("CT-1&2", vivo.ContractNumber);
    }

    [Fact]
    public async Task Backup_added_later_does_not_hide_earlier_site_downtime()
    {
        if (fx.ConnectionString is null) return;
        var m = await SeedMultiAsync();
        var w = m.W;
        // Backup (Claro) só virou link no dia 10: antes disso não segura a filial nem conta para a Claro.
        var since = Local(2026, 11, 10, 0);
        using (var scope = fx.Services!.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDb>().Devices.Where(d => d.Id == m.L2)
                .ExecuteUpdateAsync(x => x.SetProperty(d => d.LinkSince, since));
        await AddAsync(Down(w, w.Gateway, Local(2026, 11, 1, 10), Local(2026, 11, 1, 12)),
            // queda do backup antes de ser link: não conta para a Claro
            Down(w, m.L2, Local(2026, 11, 5, 10), Local(2026, 11, 5, 11)),
            Down(w, m.L2, Local(2026, 11, 20, 10), Local(2026, 11, 20, 13)));

        var r = await BuildAsync(w.Tenant, Nov1, Nov30);
        var site = Assert.Single(r.Sites);
        Assert.Equal(120, site.DownMinutes); // a queda do dia 1 continua (o backup não existia)
        var month = TimeSpan.FromDays(30);
        Assert.Equal(SlaRules.AvailabilityPercent(month, TimeSpan.FromHours(2), TimeSpan.Zero), site.AvailabilityPercent);

        var claro = r.Providers.Single(p => p.Provider == "Claro");
        Assert.Equal(SlaRules.AvailabilityPercent(Local(2026, 12, 1, 0) - since, TimeSpan.FromHours(3), TimeSpan.Zero), claro.AvailabilityPercent);
        Assert.Equal((1, 180.0), (claro.Outages, claro.AvgRepairMinutes!.Value));
        var vivo = r.Providers.Single(p => p.Provider == "Vivo");
        Assert.Equal(SlaRules.AvailabilityPercent(month, TimeSpan.FromHours(2), TimeSpan.Zero), vivo.AvailabilityPercent);
    }

    [Fact]
    public async Task Single_link_marked_mid_period_is_measured_from_then()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var since = Local(2026, 11, 16, 0);
        using (var scope = fx.Services!.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDb>().Devices.Where(d => d.Id == w.Gateway)
                .ExecuteUpdateAsync(x => x.SetProperty(d => d.LinkSince, since));
        await AddAsync(Down(w, w.Gateway, Local(2026, 11, 2, 10), Local(2026, 11, 2, 12)), // antes de ser link
            Down(w, w.Gateway, Local(2026, 11, 20, 10), Local(2026, 11, 20, 11)));
        var r = await BuildAsync(w.Tenant, Nov1, Nov30);
        var site = Assert.Single(r.Sites);
        Assert.Equal(60, site.DownMinutes);
        Assert.Equal(SlaRules.AvailabilityPercent(TimeSpan.FromDays(15), TimeSpan.FromHours(1), TimeSpan.Zero), site.AvailabilityPercent);
    }

    [Fact]
    public async Task Provider_sums_each_link_across_sites()
    {
        if (fx.ConnectionString is null) return;
        var m = await SeedMultiAsync();
        var w = m.W;
        // Segunda filial com um link Vivo: a Vivo soma os dois links (por link, não por filial).
        var site2 = new Site { TenantId = w.Tenant, Name = "Filial Norte" };
        var l3 = new Device { TenantId = w.Tenant, SiteId = site2.Id, Name = "Link 3", Ip = "10.2.0.1", Category = DeviceCategory.Link,
            IsLink = true, LinkProviderId = m.Vivo };
        await AddAsync(site2, l3, Down(w, w.Gateway, Local(2026, 12, 2, 10), Local(2026, 12, 2, 11)));

        var day = new DateOnly(2026, 12, 2);
        var r = await BuildAsync(w.Tenant, day, day);
        Assert.Equal(2, r.Sites.Count);
        Assert.All(r.Sites, s => Assert.Equal(0, s.DownMinutes)); // Claro segurou a Filial Centro
        var vivo = r.Providers.Single(p => p.Provider == "Vivo");
        Assert.Equal((2, 2), (vivo.Sites, vivo.Links));
        Assert.Equal(SlaRules.AvailabilityPercent(TimeSpan.FromHours(48), TimeSpan.FromMinutes(60), TimeSpan.Zero), vivo.AvailabilityPercent);
    }

    [Fact]
    public async Task Single_link_report_unchanged()
    {
        if (fx.ConnectionString is null) return;
        // Mesmos números de Availability_excludes_unmonitored_time_and_caps_at_now (um link, operadora pelo texto da filial).
        var w = await SeedAsync();
        var d = Local(2026, 12, 2, 0);
        await AddAsync(Down(w, w.Gateway, d.AddHours(1), d.AddHours(2)), Down(w, w.Gateway, d.AddHours(10), d.AddHours(10.5)),
            new MonitoringGap { TenantId = w.Tenant, StartedAt = d.AddHours(9), EndedAt = d.AddHours(11) });
        var day = new DateOnly(2026, 12, 2);
        var r = await BuildAsync(w.Tenant, day, day);
        var site = Assert.Single(r.Sites);
        Assert.Equal((60.0, 95.45, "Operadora X"), (site.DownMinutes, site.AvailabilityPercent!.Value, site.Provider));
        Assert.Equal(95.45, r.Totals.AvailabilityPercent);
        var prov = Assert.Single(r.Providers);
        Assert.Equal(("Operadora X", 1, 1, 2, 95.45, 45.0), (prov.Provider, prov.Sites, prov.Links, prov.Outages, prov.AvailabilityPercent!.Value, prov.AvgRepairMinutes!.Value));
        Assert.Null(prov.ProviderId);
    }

    [Theory]
    [InlineData(2.0, 2)]   // contrato 2 h: 3 h e 5 h passam do contrato
    [InlineData(null, 1)]  // sem contrato: vale o SLA (4 h) — só a de 5 h
    [InlineData(8.0, 0)]   // contrato 8 h substitui o SLA: nenhuma passou
    public async Task Contract_repair_hours_counts_late(double? contractHours, int expectedLate)
    {
        if (fx.ConnectionString is null) return;
        var m = await SeedMultiAsync(contractHours);
        var w = m.W;
        var s = Local(2026, 12, 1, 8);
        var inc = Inc(w, w.Gateway, s, s.AddHours(3), 240, SlaCause.Operadora, SlaLevel.Critical); // 3 h, prazo SLA 4 h: no prazo
        inc.LinkProviderId = m.Vivo; inc.CircuitId = "C-1"; inc.LinkRole = LinkRole.Primary;
        // Atrasado também no SLA: conta uma vez só.
        var late = Inc(w, w.Gateway, s.AddHours(5), s.AddHours(10), 240, SlaCause.Operadora, SlaLevel.Critical);
        late.LinkProviderId = m.Vivo;
        await AddAsync(inc, late);

        var r = await BuildAsync(w.Tenant, Dec1, Dec31);
        Assert.Equal(1, r.Totals.Late); // o % do SLA não muda: o contrato só vale para a operadora
        var vivo = r.Providers.Single(p => p.Provider == "Vivo");
        Assert.Equal(expectedLate, vivo.Late);
        Assert.Equal(contractHours, vivo.ContractRepairHours);
        Assert.Equal(0, r.Providers.Single(p => p.Provider == "Claro").Late);
        var row = r.Incidents.Single(i => i.Id == inc.Id);
        Assert.Equal(("Vivo", "C-1", LinkRole.Primary), (row.Provider, row.CircuitId, row.LinkRole));
    }

    [Fact]
    public async Task Deleted_provider_keeps_incident_rows()
    {
        if (fx.ConnectionString is null) return;
        var m = await SeedMultiAsync();
        var w = m.W;
        var s = Local(2026, 12, 1, 8);
        var inc = Inc(w, w.Gateway, s, s.AddHours(6), 240, SlaCause.Operadora, SlaLevel.Critical);
        inc.LinkProviderId = m.Vivo; inc.CircuitId = "C-1"; inc.LinkRole = LinkRole.Primary;
        await AddAsync(inc);
        using (var scope = fx.Services!.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<AppDb>().LinkProviders.Where(p => p.Id == m.Vivo).ExecuteDeleteAsync());

        var r = await BuildAsync(w.Tenant, Dec1, Dec31);
        var row = Assert.Single(r.Incidents);
        Assert.Null(row.Provider);
        Assert.Equal(("C-1", LinkRole.Primary), (row.CircuitId, row.LinkRole));
        Assert.Equal(1, r.Totals.Late);
        Assert.DoesNotContain(r.Providers, p => p.Provider == "Vivo");
        // O link sem operadora cai no texto antigo da filial.
        Assert.Equal("Operadora X + Claro", Assert.Single(r.Sites).Provider);
    }

    [Fact]
    public async Task Provider_with_incident_but_no_link_still_listed()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        var oi = new LinkProvider { TenantId = w.Tenant, Name = "Oi", SupportEmail = "noc@oi.example" };
        var unused = new LinkProvider { TenantId = w.Tenant, Name = "Sem uso" };
        var s = Local(2026, 12, 1, 8);
        var inc = Inc(w, w.Pc, s, s.AddHours(6), 240, SlaCause.Operadora, SlaLevel.Critical);
        inc.LinkProviderId = oi.Id;
        await AddAsync(oi, unused, inc);

        var r = await BuildAsync(w.Tenant, Dec1, Dec31);
        var row = r.Providers.Single(p => p.Provider == "Oi");
        Assert.Equal((0, 0, 1, "noc@oi.example"), (row.Sites, row.Links, row.Late, row.SupportEmail));
        Assert.Null(row.AvailabilityPercent);
        Assert.DoesNotContain(r.Providers, p => p.Provider == "Sem uso");
        Assert.Equal(0, r.Providers.Single(p => p.Provider == "Operadora X").Late); // incidente da Oi não conta para outra
    }

    // ---------- E-mail mensal ----------
    private static SlaReport EmailReport(IReadOnlyList<SlaIncidentRow>? incidents = null, string site = "Filial Centro") => new(
        "Empresa X", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), Local(2026, 10, 1, 8),
        new SlaTotals(92, 95, 80, 23, 2, 0, 0, 125, 99.9),
        [new SlaLevelRow(SlaLevel.High, 480, 23, 2)], [], incidents ?? [], [], [],
        [new SlaMonthRow("2026-10", 88.5), new SlaMonthRow("2026-11", 92)], 0,
        new SlaTargetsDto(240, 480, 1440, false, "08:00", "18:00", [1, 2, 3, 4, 5, 6], "America/Fortaleza", 99.5));

    private static SlaIncidentRow Row(string site) => new(1, site, "Dev", SlaLevel.High, SlaCause.Operadora,
        Local(2026, 11, 3, 8), Local(2026, 11, 3, 20), SlaOutcome.Late, 700, null, Local(2026, 11, 3, 16));

    [Fact]
    public void Email_renders_percent_and_portuguese_period()
    {
        var (subject, html, text) = SlaReportEmail.Render(EmailReport());
        Assert.Contains("novembro de 2026", subject);
        Assert.Contains("92%", html);
        Assert.Contains("Operadora", html);
        Assert.Contains("92%", text);
        Assert.Contains("92,5%", SlaReportEmail.Render(EmailReport() with { Totals = EmailReport().Totals with { OnTimePercent = 92.5 } }).Html);
    }

    [Fact]
    public void Email_shows_on_time_goal_with_gauge_colors()
    {
        // geral 92 (meta 90 → verde), TI 95 (verde), Operadora 80 (até 10 pontos abaixo → laranja)
        var (_, html, text) = SlaReportEmail.Render(EmailReport());
        Assert.Contains("meta 90%", html);
        Assert.Contains("No prazo (geral): 92% (meta 90%)", text);
        Assert.Contains("color:#1f8f3a'>92%", html);
        Assert.Contains("color:#b45309'>80%", html);
        var low = EmailReport() with
        {
            Totals = EmailReport().Totals with { OperadoraPercent = 79.9, TiPercent = null },
            Targets = EmailReport().Targets with { OnTimeTargetPercent = 95 },
        };
        var (_, lowHtml, lowText) = SlaReportEmail.Render(low);
        Assert.Contains("meta 95%", lowText);
        Assert.Contains("color:#d70015'>79,9%", lowHtml);   // mais de 10 pontos abaixo → vermelho
        Assert.Contains("color:#b45309'>92%", lowHtml);     // 92 com meta 95 → laranja
        Assert.Contains("color:#111827'>—", lowHtml);       // sem dados: neutro, nunca verde
    }

    [Fact]
    public void Email_lists_providers_with_contact_and_contract()
    {
        var r = EmailReport() with
        {
            Providers = [new SlaProviderRow("Vivo <SP>", 2, 99.9, 3, 45, 1, Guid.NewGuid(), 3, "0800 <15>", "noc@vivo.example",
                "CT-1&2", 4)],
        };
        var (_, html, text) = SlaReportEmail.Render(r);
        Assert.Contains("Vivo &lt;SP&gt;", html);
        Assert.Contains("0800 &lt;15&gt;", html);
        Assert.Contains("CT-1&amp;2", html);
        Assert.Contains("noc@vivo.example", html);
        Assert.DoesNotContain("<SP>", html);
        Assert.Contains("0800 <15>", text);
        Assert.Contains("CT-1&2", text);
    }

    [Fact]
    public void Email_escapes_html_in_names()
    {
        var (_, html, _) = SlaReportEmail.Render(EmailReport([Row("<script>x</script>")]));
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<script>", html);
    }

    [Fact]
    public void Email_empty_report_says_no_incidents()
    {
        var (_, html, text) = SlaReportEmail.Render(EmailReport() with { Totals = new SlaTotals(null, null, null, 0, 0, 0, 0, null, null) });
        Assert.Contains("Nenhum incidente no período", html);
        Assert.Contains("Nenhum incidente no período", text);
    }

    [Fact]
    public void Email_floors_percentages_like_the_page()
    {
        var r = EmailReport() with { Totals = EmailReport().Totals with { OnTimePercent = 99.96, TiPercent = 66.6, AvailabilityPercent = 99.996 } };
        var (_, html, text) = SlaReportEmail.Render(r);
        Assert.Contains("99,9%", html);          // nunca "100%" com atraso
        Assert.DoesNotContain("100%", text);
        Assert.Contains("66,6%", html);
        Assert.Contains("Disponibilidade dos links: 99,99%", text); // disponibilidade com 2 casas, como a tela
        Assert.Equal("99,95%", SlaReportEmail.Pct(99.95, 2));
        Assert.Equal("99,5%", SlaReportEmail.Pct(99.5, 2));
        Assert.Equal("92%", SlaReportEmail.Pct(92));
        Assert.Equal("66,6%", SlaReportEmail.Pct(SlaRules.OnTimePercent(2, 1)));
    }

    [Fact]
    public void Email_worst_delays_show_time_past_deadline()
    {
        var a = Row("Filial A") with { Id = 1, CountedMinutes = 700, LateMinutes = 60 };
        var b = Row("Filial B") with { Id = 2, CountedMinutes = 100, LateMinutes = 185 };
        var (_, html, text) = SlaReportEmail.Render(EmailReport([a, b]));
        Assert.Contains("+3h05 além do prazo", text);
        Assert.Contains("+1h00 além do prazo", text);
        Assert.Contains("+3h05", html);
        Assert.True(html.IndexOf("Filial B", StringComparison.Ordinal) < html.IndexOf("Filial A", StringComparison.Ordinal)); // maior atraso primeiro
        Assert.DoesNotContain("11h40", html); // não é o tempo total contado
        Assert.Contains("Tempo médio de solução", html);
        Assert.Contains("Tempo médio de solução", text);
    }

    [Fact]
    public void Email_without_incidents_keeps_availability_and_says_since_when_measured()
    {
        var r = EmailReport() with
        {
            MeasuredSince = Local(2026, 11, 10, 9),
            Totals = new SlaTotals(null, null, null, 0, 0, 0, 0, null, 99.5),
        };
        var (_, html, text) = SlaReportEmail.Render(r);
        Assert.Contains("Nenhum incidente no período", html);
        Assert.Contains("SLA medido desde 10/11/2026", html);
        Assert.Contains("SLA medido desde 10/11/2026", text);
        Assert.Contains("Disponibilidade dos links: 99,5%", text);
        Assert.Contains("99,5%", html);
        // Medição anterior ao período: sem aviso.
        Assert.DoesNotContain("medido desde", SlaReportEmail.Render(EmailReport()).Html);
    }

    [Fact]
    public async Task Enabling_monthly_report_first_time_starts_with_current_month()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        await SlaEndpoints.SaveSettingsAsync(db, w.Tenant, ValidSettings() with { ReportEnabled = false }, Now, default);
        Assert.Null((await db.SlaSettings.AsNoTracking().FirstAsync(x => x.TenantId == w.Tenant)).LastReportMonth);

        // Ligado pela primeira vez em 03/12: novembro (não medido inteiro) não é enviado; o primeiro será o de dezembro.
        await SlaEndpoints.SaveSettingsAsync(db, w.Tenant, ValidSettings(), Now, default);
        Assert.Equal("2026-11", (await db.SlaSettings.AsNoTracking().FirstAsync(x => x.TenantId == w.Tenant)).LastReportMonth);
        Assert.False(SlaMonthlySchedule.IsDue(Local(2026, 12, 20, 9), "America/Fortaleza", "2026-11", out _));
        Assert.True(SlaMonthlySchedule.IsDue(Local(2027, 1, 1, 8), "America/Fortaleza", "2026-11", out var m));
        Assert.Equal("2026-12", m);

        // Desligar e religar depois de já ter enviado não mexe no último mês enviado.
        await SlaEndpoints.SaveSettingsAsync(db, w.Tenant, ValidSettings() with { ReportEnabled = false }, Now.AddMonths(2), default);
        await SlaEndpoints.SaveSettingsAsync(db, w.Tenant, ValidSettings(), Now.AddMonths(2), default);
        Assert.Equal("2026-11", (await db.SlaSettings.AsNoTracking().FirstAsync(x => x.TenantId == w.Tenant)).LastReportMonth);
    }

    [Fact]
    public void Month_ending_before_measurement_is_detected()
    {
        var tz = "America/Fortaleza";
        Assert.True(SlaMonthlySchedule.EndsBeforeMeasurement("2026-11", Local(2026, 12, 2, 9), tz));
        Assert.True(SlaMonthlySchedule.EndsBeforeMeasurement("2026-11", Local(2026, 12, 1, 0), tz));   // terminou exatamente no início
        Assert.False(SlaMonthlySchedule.EndsBeforeMeasurement("2026-11", Local(2026, 11, 30, 23), tz)); // última hora medida
        Assert.False(SlaMonthlySchedule.EndsBeforeMeasurement("2026-11", Local(2026, 10, 1, 0), tz));
    }

    [Fact]
    public async Task Monthly_reporter_skips_unmeasured_month_without_emailing()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(measuredSince: Local(2026, 12, 2, 9));
        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var s = await db.SlaSettings.FirstAsync(x => x.TenantId == w.Tenant);
            s.ReportEnabled = true;
            s.ReportRecipients = "diretoria@empresa.com.br"; // LastReportMonth continua null (configuração antiga)
            await db.SaveChangesAsync();
        }
        // Sem remetente de e-mail: se tentasse enviar, falharia e o mês não seria marcado.
        var reporter = new SlaMonthlyReporter(fx.Services!.GetRequiredService<IServiceScopeFactory>(), null!,
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SlaMonthlyReporter>.Instance);
        await reporter.RunOnceAsync(Local(2026, 12, 3, 9), default);

        using var check = fx.Services!.CreateScope();
        Assert.Equal("2026-11", (await check.ServiceProvider.GetRequiredService<AppDb>().SlaSettings.AsNoTracking()
            .FirstAsync(x => x.TenantId == w.Tenant)).LastReportMonth);
    }

    [Fact]
    public void Schedule_due_on_first_after_8am_once()
    {
        var tz = "America/Fortaleza";
        Assert.False(SlaMonthlySchedule.IsDue(Local(2026, 12, 1, 7, 59), tz, null, out _));
        Assert.True(SlaMonthlySchedule.IsDue(Local(2026, 12, 1, 8), tz, null, out var month));
        Assert.Equal("2026-11", month);
        Assert.False(SlaMonthlySchedule.IsDue(Local(2026, 12, 1, 8), tz, "2026-11", out _));
        Assert.True(SlaMonthlySchedule.IsDue(Local(2026, 12, 5, 10), tz, null, out month));
        Assert.Equal("2026-11", month);
        Assert.False(SlaMonthlySchedule.IsDue(Local(2026, 12, 5, 10), tz, "2026-11", out _));
    }
    [Fact]
    public async Task Open_now_for_tv_is_sorted_by_due_and_skips_canceled()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync(disabledCategories: [nameof(DeviceCategory.Printer)]);
        var soon = Inc(w, w.Gateway, Now.AddHours(-3), null, 240, SlaCause.Operadora, SlaLevel.Critical);
        var later = Inc(w, w.Pc, Now.AddMinutes(-10), null, 480);
        await AddAsync(later, soon,
            Inc(w, w.Printer, Now.AddHours(-1), null, 60),          // tipo não monitorado
            Inc(w, Guid.NewGuid(), Now.AddHours(-1), null, 60),     // equipamento excluído
            Inc(w, w.Pc, Now.AddHours(-2), Now.AddHours(-1), 60));  // resolvido

        using var scope = fx.Services!.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        Assert.Equal(2, await SlaCancellation.CancelOrphansAsync(db, w.Tenant, Now)); // tipo não monitorado + excluído
        var open = await new SlaReportBuilder(db).OpenNowAsync(w.Tenant, Now, 5);
        var rows = open.Items;
        Assert.Equal([soon.Id, later.Id], rows.Select(r => r.Id));
        Assert.Equal("Filial Centro", rows[0].SiteName);
        Assert.Equal(Now.AddHours(1), rows[0].DueAt);
        Assert.Equal(60, rows[0].RemainingMinutes);
        Assert.Equal((2, 0), (open.Total, open.Late));
        // Lista limitada, totais de todos (o título do quadro não subestima).
        await AddAsync(Inc(w, w.Pc, Now.AddHours(-10), null, 60));
        var one = await new SlaReportBuilder(db).OpenNowAsync(w.Tenant, Now, 1);
        Assert.Single(one.Items);
        Assert.Equal((3, 1), (one.Total, one.Late));
        Assert.Equal(SlaOutcome.OpenLate, one.Items[0].Outcome);
        Assert.Equal(9 * 60, one.Items[0].LateMinutes);
        Assert.Equal(60, one.Items[0].TargetMinutes);
    }

    [Fact]
    public async Task Dashboard_sla_box_only_when_show_on_tv_and_never_creates_settings()
    {
        if (fx.ConnectionString is null) return;
        var w = await SeedAsync();
        await AddAsync(Inc(w, w.Pc, DateTimeOffset.UtcNow.AddMinutes(-10), null, 480));
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();

        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            Assert.Null((await new DashboardBuilder(db, config).BuildAsync(w.Tenant)).Sla); // ShowOnTv = false (padrão)

            var settings = await db.SlaSettings.FirstAsync(s => s.TenantId == w.Tenant);
            settings.ShowOnTv = true;
            await db.SaveChangesAsync();
            var sla = (await new DashboardBuilder(db, config).BuildAsync(w.Tenant)).Sla;
            Assert.NotNull(sla);
            Assert.Equal(SlaOutcome.OpenOnTime, Assert.Single(sla).Outcome);
            var snap = await new DashboardBuilder(db, config).BuildAsync(w.Tenant);
            Assert.Equal((1, 0), (snap.SlaOpenTotal, snap.SlaOpenLate));

            // Sem configuração gravada: desligado, e o painel não cria a linha.
            db.SlaSettings.Remove(settings);
            await db.SaveChangesAsync();
            Assert.Null((await new DashboardBuilder(db, config).BuildAsync(w.Tenant)).Sla);
            Assert.False(await db.SlaSettings.AnyAsync(s => s.TenantId == w.Tenant));
        }
    }
}

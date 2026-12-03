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
}

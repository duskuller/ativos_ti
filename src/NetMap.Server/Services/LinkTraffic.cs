using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>
/// Velocidade dos links: grava a última medição no estado, soma no bloco de 5 minutos do gráfico e decide o aviso
/// "link quase cheio" (regras em <see cref="TrafficRules"/>).
/// </summary>
public static class LinkTrafficRecorder
{
    /// <summary>Medição nova (mais recente que a gravada e com hora plausível)?</summary>
    public static bool IsNew(DeviceState state, LinkTraffic t, DateTimeOffset now) =>
        (state.TrafficAt is null || t.At > state.TrafficAt) && t.At <= now.AddMinutes(5) && t.At >= now.AddHours(-1);

    /// <summary>Maior % (download ou upload) da velocidade contratada.</summary>
    public static int? MaxPercent(double inMbps, double outMbps, int? contracted) =>
        TrafficRules.Percent(Math.Max(inMbps, outMbps), contracted);

    /// <summary>Grava a medição no estado e devolve o evento do aviso (None se em manutenção ou sem velocidade contratada).</summary>
    public static TrafficEvent Apply(DeviceState state, Device device, LinkTraffic t, bool inMaintenance)
    {
        state.TrafficInMbps = Math.Round(t.InMbps, 2);
        state.TrafficOutMbps = Math.Round(t.OutMbps, 2);
        state.TrafficAt = t.At.ToUniversalTime();
        if (inMaintenance || device.BandwidthMbps is not > 0) return TrafficEvent.None;
        var (next, ev) = TrafficRules.Evaluate(new TrafficAlertState(state.TrafficAboveSince, state.TrafficFull),
            MaxPercent(t.InMbps, t.OutMbps, device.BandwidthMbps), t.At);
        state.TrafficAboveSince = next.AboveSince;
        state.TrafficFull = next.Full;
        return ev;
    }

    public static DateTimeOffset BucketOf(DateTimeOffset at)
    {
        var u = at.ToUniversalTime();
        var size = TrafficRules.BucketSize.Ticks;
        return new DateTimeOffset(u.Ticks - u.Ticks % size, TimeSpan.Zero);
    }

    /// <summary>Soma a medição no bloco de 5 minutos (upsert atômico; média e pico).</summary>
    public static Task AddSampleAsync(AppDb db, Guid tenantId, Guid deviceId, LinkTraffic t, CancellationToken ct)
    {
        var bucket = BucketOf(t.At);
        double i = Math.Round(t.InMbps, 2), o = Math.Round(t.OutMbps, 2);
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "LinkTrafficSamples" ("TenantId", "DeviceId", "BucketStart", "InAvg", "OutAvg", "InMax", "OutMax", "Samples")
            VALUES ({tenantId}, {deviceId}, {bucket}, {i}, {o}, {i}, {o}, 1)
            ON CONFLICT ("DeviceId", "BucketStart") DO UPDATE SET
                "InAvg" = ("LinkTrafficSamples"."InAvg" * "LinkTrafficSamples"."Samples" + EXCLUDED."InAvg") / ("LinkTrafficSamples"."Samples" + 1),
                "OutAvg" = ("LinkTrafficSamples"."OutAvg" * "LinkTrafficSamples"."Samples" + EXCLUDED."OutAvg") / ("LinkTrafficSamples"."Samples" + 1),
                "InMax" = GREATEST("LinkTrafficSamples"."InMax", EXCLUDED."InMax"),
                "OutMax" = GREATEST("LinkTrafficSamples"."OutMax", EXCLUDED."OutMax"),
                "Samples" = "LinkTrafficSamples"."Samples" + 1
            """, ct);
    }

    /// <summary>Texto "Download 188 Mb/s (94%) · Upload 46 Mb/s (23%) de 200 Mb contratados".</summary>
    public static string Describe(double inMbps, double outMbps, int? contracted)
    {
        string Part(string label, double v) =>
            $"{label} {TrafficRules.FormatMbps(v)}" + (TrafficRules.Percent(v, contracted) is { } p ? $" ({p}%)" : "");
        var text = $"{Part("Download", inMbps)} · {Part("Upload", outMbps)}";
        return contracted is > 0 ? $"{text} de {contracted} Mb contratados" : text;
    }

    /// <summary>Medição recente o bastante para aparecer no painel (o agente mede a cada minuto).</summary>
    public static bool IsFresh(DeviceState? s, DateTimeOffset now) => s?.TrafficAt is { } at && now - at <= TimeSpan.FromMinutes(5);

    /// <summary>Lista de portas gravada para o equipamento (vazia se nunca leu).</summary>
    public static IReadOnlyList<NetInterface> Interfaces(DeviceState? s)
    {
        if (string.IsNullOrWhiteSpace(s?.InterfacesJson)) return [];
        try { return JsonSerializer.Deserialize<List<NetInterface>>(s.InterfacesJson, JsonDefaults.Options) ?? []; }
        catch (JsonException) { return []; }
    }
}

/// <summary>Apaga o histórico de tráfego com mais de <see cref="TrafficRules.RetentionDays"/> dias (uma vez por dia).</summary>
public sealed class TrafficHistoryCleaner(IServiceScopeFactory scopes, ILogger<TrafficHistoryCleaner> log, TimeProvider time) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(5), time, ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                var limit = time.GetUtcNow().AddDays(-TrafficRules.RetentionDays);
                var n = await db.LinkTrafficSamples.IgnoreQueryFilters().Where(x => x.BucketStart < limit).ExecuteDeleteAsync(ct);
                if (n > 0) log.LogInformation("Histórico de tráfego: {Count} registro(s) antigos apagados", n);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogError(ex, "Falha ao limpar o histórico de tráfego dos links"); }
            try { await Task.Delay(TimeSpan.FromHours(24), time, ct); } catch (OperationCanceledException) { return; }
        }
    }
}

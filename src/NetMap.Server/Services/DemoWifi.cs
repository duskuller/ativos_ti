using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;
using Npgsql;
using NpgsqlTypes;

namespace NetMap.Server.Services;

/// <summary>
/// Modo demonstração das antenas: plantas fictícias (matriz com dois andares e a loja de Recife), antenas posicionadas,
/// 30 dias de histórico e uma leitura simulada do ExtremeCloud IQ a cada 5 minutos. Só roda com <c>Demo:Enabled</c>.
/// </summary>
public static class DemoWifi
{
    private enum Curve { Office, Meeting, Lunch, Store }

    private sealed record ApSpec(string Name, string Plan, double X, double Y, int Peak, Curve Curve, bool Disconnected = false, bool AlwaysFull = false);

    /// <summary>Plantas da demonstração, pelo nome da filial (há várias filiais em Fortaleza).</summary>
    private sealed record PlanSpec(string Site, string Key, string Name, int Order, string Resource);

    private static readonly PlanSpec[] Plans =
    [
        new("Matriz Fortaleza", "terreo", "Térreo", 0, "planta-terreo.png"),
        new("Matriz Fortaleza", "andar1", "1º andar", 1, "planta-andar1.png"),
        new("Filial Recife", "loja", "Loja", 0, "planta-loja.png"),
    ];

    // Posições em fração da planta (a planta de demonstração tem 1000 × 560 unidades).
    private static readonly Dictionary<string, ApSpec[]> Aps = new()
    {
        ["Matriz Fortaleza"] =
        [
            new("AP-RECEPCAO", "terreo", 160, 160, 9, Curve.Office),
            new("AP-ATENDIMENTO", "terreo", 500, 170, 36, Curve.Office),
            new("AP-FINANCEIRO", "terreo", 830, 170, 29, Curve.Office),
            new("AP-REUNIAO", "terreo", 170, 430, 26, Curve.Meeting),
            new("AP-TI", "terreo", 440, 470, 5, Curve.Office),
            new("AP-COPA", "terreo", 660, 470, 18, Curve.Lunch),
            new("AP-ESCRITORIO-1", "andar1", 220, 200, 38, Curve.Office),
            new("AP-ESCRITORIO-2", "andar1", 520, 200, 31, Curve.Office),
            new("AP-DIRETORIA", "andar1", 830, 160, 7, Curve.Office),
            new("AP-TREINAMENTO", "andar1", 200, 465, 34, Curve.Meeting),
        ],
        ["Filial Recife"] =
        [
            new("AP-SALAO", "loja", 330, 240, 47, Curve.Store, AlwaysFull: true),
            new("AP-CAIXAS", "loja", 300, 490, 30, Curve.Store),
            new("AP-ACOUGUE", "loja", 850, 140, 8, Curve.Store),
            new("AP-PADARIA", "loja", 850, 320, 14, Curve.Store),
            new("AP-DEPOSITO", "loja", 850, 480, 4, Curve.Office, Disconnected: true),
        ],
    };

    private static double Shape(Curve c, double h) => c switch
    {
        Curve.Office => Bump(h, 10, 2.2) * 0.95 + Bump(h, 15, 2.5) - 0.25 * Bump(h, 12.5, 0.8),
        Curve.Meeting => Bump(h, 10, 1) + Bump(h, 15, 1.1),
        Curve.Lunch => 0.35 * Bump(h, 9, 1.5) + Bump(h, 12.3, 0.9) + 0.3 * Bump(h, 15.5, 1),
        _ => 0.55 * Bump(h, 11, 2) + Bump(h, 18, 2.2),
    };

    private static double Bump(double h, double center, double width) => Math.Exp(-Math.Pow(h - center, 2) / (2 * width * width));

    private static double DayFactor(Curve c, DayOfWeek d) => c == Curve.Store
        ? d switch { DayOfWeek.Saturday => 1.15, DayOfWeek.Sunday => 0.8, _ => 1 }
        : d switch { DayOfWeek.Saturday => 0.35, DayOfWeek.Sunday => 0.05, _ => 1 };

    private static int Clients(ApSpec s, DateTimeOffset at, Random rnd, bool now)
    {
        var local = at.ToOffset(TimeSpan.FromHours(-3));
        var h = local.TimeOfDay.TotalHours;
        var v = s.Peak * Math.Min(1.05, Shape(s.Curve, h)) * DayFactor(s.Curve, local.DayOfWeek) * (0.85 + rnd.NextDouble() * 0.3);
        if (now && s.AlwaysFull) v = Math.Max(v, 42 + rnd.Next(0, 7)); // na demonstração a antena "cheia" está sempre cheia agora
        return Math.Max(0, (int)Math.Round(v));
    }

    /// <summary>Plantas, antenas e 30 dias de histórico (uma vez só: quando a empresa ainda não tem planta).</summary>
    public static async Task SeedAsync(AppDb db, Guid tenantId, DateTimeOffset now, CancellationToken ct)
    {
        if (await db.FloorPlans.AnyAsync(p => p.TenantId == tenantId, ct)) return;
        var sites = await db.Sites.Where(s => s.TenantId == tenantId).ToListAsync(ct);
        var asm = typeof(DemoWifi).Assembly;
        var created = new List<(Device Device, ApSpec Spec)>();
        foreach (var group in Plans.GroupBy(p => p.Site))
        {
            var site = sites.FirstOrDefault(s => s.Name == group.Key);
            if (site is null) continue;
            var existing = await db.Devices.Where(d => d.SiteId == site.Id).ToListAsync(ct);
            var net = existing.FirstOrDefault(d => d.Category == DeviceCategory.AccessPoint)?.Ip is { } apIp
                ? apIp[..apIp.LastIndexOf('.')] : "10.250.0";
            var planIds = new Dictionary<string, Guid>();
            foreach (var p in group)
            {
                using var stream = asm.GetManifestResourceStream($"NetMap.Server.Resources.demo.{p.Resource}");
                if (stream is null) continue;
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms, ct);
                var bytes = ms.ToArray();
                var size = WifiRules.ImageSize(bytes) ?? (1600, 896);
                var plan = new FloorPlan
                {
                    TenantId = tenantId, SiteId = site.Id, Name = p.Name, SortOrder = p.Order, ContentType = "image/png", Image = bytes,
                    Width = size.Width, Height = size.Height, UpdatedAt = now,
                };
                db.FloorPlans.Add(plan);
                planIds[p.Key] = plan.Id;
            }
            // A antena que já existia na filial vira a primeira da lista; as outras são criadas.
            var oldAp = existing.FirstOrDefault(d => d.Category == DeviceCategory.AccessPoint);
            var octet = 21;
            foreach (var spec in Aps[group.Key])
            {
                Device d;
                if (oldAp is not null) { d = oldAp; d.Name = spec.Name; oldAp = null; }
                else
                {
                    while (existing.Any(x => x.Ip == $"{net}.{octet}")) octet++;
                    d = new Device
                    {
                        TenantId = tenantId, SiteId = site.Id, Name = spec.Name, Ip = $"{net}.{octet++}", Category = DeviceCategory.AccessPoint,
                        Sector = "Geral",
                    };
                    d.State = new DeviceState { DeviceId = d.Id, TenantId = tenantId, Status = DeviceStatus.Up, Since = now.AddDays(-12), LastUpdate = now, LatencyMs = 3 };
                    db.Devices.Add(d);
                }
                if (planIds.TryGetValue(spec.Plan, out var pid)) (d.FloorPlanId, d.PlanX, d.PlanY) = (pid, spec.X / 1000, spec.Y / 560);
                created.Add((d, spec));
            }
        }
        await db.SaveChangesAsync(ct);

        // Antenas de demonstração sem planta (as outras filiais): só o número de aparelhos.
        var others = await db.Devices.Where(d => d.TenantId == tenantId && d.Category == DeviceCategory.AccessPoint && d.FloorPlanId == null).ToListAsync(ct);
        var all = created.Concat(others.Select(d => (d, SpecFor(d)))).ToList();

        var rnd = new Random(11);
        var start = WifiRules.BucketOf(now.AddDays(-30));
        var end = WifiRules.BucketOf(now);
        if (db.Database.GetDbConnection() is NpgsqlConnection conn)
        {
            await db.Database.OpenConnectionAsync(ct);
            try
            {
                await using var w = await conn.BeginBinaryImportAsync(
                    "COPY \"WifiClientSamples\" (\"TenantId\", \"DeviceId\", \"BucketStart\", \"Clients\", \"MaxClients\", \"Samples\") FROM STDIN (FORMAT BINARY)", ct);
                foreach (var (d, spec) in all)
                {
                    if (spec.Disconnected) continue;
                    for (var b = start; b < end; b += WifiRules.BucketSize)
                    {
                        var c = Clients(spec, b, rnd, false);
                        await w.StartRowAsync(ct);
                        await w.WriteAsync(tenantId, NpgsqlDbType.Uuid, ct);
                        await w.WriteAsync(d.Id, NpgsqlDbType.Uuid, ct);
                        await w.WriteAsync(b, NpgsqlDbType.TimestampTz, ct);
                        await w.WriteAsync((double)c, NpgsqlDbType.Double, ct);
                        await w.WriteAsync(c + rnd.Next(0, 4), NpgsqlDbType.Integer, ct);
                        await w.WriteAsync(1, NpgsqlDbType.Integer, ct);
                    }
                }
                await w.CompleteAsync(ct);
            }
            finally { await db.Database.CloseConnectionAsync(); }
        }
    }

    private static ApSpec SpecFor(Device d)
    {
        if (Aps.Values.SelectMany(x => x).FirstOrDefault(s => s.Name == d.Name) is { } known) return known;
        var peak = 6 + Math.Abs(d.Id.GetHashCode() % 18);
        return new ApSpec(d.Name, "", 0, 0, peak, Curve.Store);
    }

    /// <summary>Leitura simulada do ExtremeCloud IQ (todas as antenas da empresa de demonstração).</summary>
    public static async Task TickAsync(AppDb db, WifiSync sync, Guid tenantId, DateTimeOffset now, Random rnd, CancellationToken ct)
    {
        var aps = await db.Devices.AsNoTracking().Where(d => d.TenantId == tenantId && d.Enabled && d.Category == DeviceCategory.AccessPoint)
            .ToListAsync(ct);
        var list = aps.Select(d =>
        {
            var s = SpecFor(d);
            return new XiqAp(d.Id.ToString("N"), d.Name, d.Ip, null, null, !s.Disconnected, s.Disconnected ? 0 : Clients(s, now, rnd, true),
                s.Peak > 30 ? "AP305C" : "AP302W");
        }).ToList();
        if (list.Count > 0) await sync.ApplyAsync(tenantId, list, now, ct);
    }
}

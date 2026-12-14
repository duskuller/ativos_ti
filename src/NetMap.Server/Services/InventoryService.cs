using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>Detalhe guardado em <see cref="MachineInventory.DataJson"/> (o que a página de atualizações mostra).</summary>
public sealed record InventoryDetail(OsInfo? Os, List<PendingUpdate> Updates, List<AppUpdate>? Apps, string? OfficeVersion,
    string? OfficeChannel, DateTimeOffset? LastUpdateInstalledAt, List<string>? Errors, LogonInfo? LastLogon = null,
    List<DiskInfo>? Disks = null, SecurityInfo? Security = null, HardwareInfo? Hardware = null,
    /// <summary>Discos que já geraram aviso de "quase cheio" (estado do servidor, não vem do PC).</summary>
    List<string>? DisksAlerted = null);

/// <summary>Recebe o envio do coletor de cada PC, guarda a última coleta e liga a máquina ao equipamento cadastrado.</summary>
public static partial class InventoryService
{
    public const int MaxBodyBytes = 512 * 1024;
    public const int MaxUpdates = 1000;
    public const int MaxApps = 1000;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]{0,62}$")]
    private static partial Regex HostRegex();

    /// <summary>Nome de máquina aceitável (NetBIOS/DNS). Mensagem de erro ou null.</summary>
    public static string? ValidateHost(string? host) =>
        string.IsNullOrWhiteSpace(host) ? "Informe o nome da máquina."
        : !HostRegex().IsMatch(host.Trim()) ? "Nome de máquina inválido." : null;

    private static string? Cut(string? s, int max) => s is null ? null : (s = s.Trim()).Length <= max ? s : s[..max];

    /// <summary>Classifica e corta o que veio do PC (sem rejeitar o envio por um texto grande).</summary>
    internal static InventoryDetail ToDetail(InventoryReport r) => new(
        r.Os is null ? null : new OsInfo(Cut(r.Os.Caption, 120), Cut(r.Os.Version, 40), Cut(r.Os.Build, 40),
            Cut(r.Os.DisplayVersion, 20), Cut(r.Os.Architecture, 20), r.Os.LastBootAt),
        (r.Updates ?? []).Where(u => !string.IsNullOrWhiteSpace(u.Title)).Take(MaxUpdates)
            .Select(u => InventoryRules.Classify(u with
            {
                Title = Cut(u.Title, 300)!,
                Kb = Cut(u.Kb, 20),
                Severity = Cut(u.Severity, 20),
                Categories = u.Categories?.Take(10).Select(c => Cut(c, 80)!).Where(c => c.Length > 0).ToList(),
                SizeMb = u.SizeMb is { } mb && double.IsFinite(mb) && mb >= 0 ? Math.Round(mb, 1) : null,
            }))
            .OrderBy(u => u.Kind).ThenBy(u => u.Title).ToList(),
        r.Apps?.Where(a => !string.IsNullOrWhiteSpace(a.Name)).Take(MaxApps)
            .Select(a => new AppUpdate(Cut(a.Name, 150)!, Cut(a.Id, 150), Cut(a.CurrentVersion, 60), Cut(a.AvailableVersion, 60)))
            .OrderBy(a => a.Name).ToList(),
        Cut(r.OfficeVersion, 40), Cut(r.OfficeChannel, 60), r.LastUpdateInstalledAt,
        r.Errors?.Take(20).Select(e => Cut(e, 300)!).Where(e => e.Length > 0).ToList() is { Count: > 0 } errs ? errs : null,
        r.LastLogon is { } l && (!string.IsNullOrWhiteSpace(l.User) || !string.IsNullOrWhiteSpace(l.CurrentUser))
            ? new LogonInfo(Cut(l.User, 120), l.At, Cut(l.CurrentUser, 120)) : null,
        r.Disks?.Where(d => !string.IsNullOrWhiteSpace(d.Drive)).Take(MaxDisks)
            .Select(d => new DiskInfo(Cut(d.Drive, 10)!.ToUpperInvariant(), Cut(d.Label, 60), Gb(d.SizeGb), Gb(d.FreeGb)))
            .DistinctBy(d => d.Drive).OrderBy(d => d.Drive).ToList() is { Count: > 0 } disks ? disks : null,
        r.Security is { } sec ? new SecurityInfo(Cut(sec.AntivirusName, 120), sec.AntivirusEnabled, sec.RealTimeProtection,
            sec.SignaturesUpToDate, sec.SignaturesUpdatedAt, sec.FirewallEnabled,
            sec.FirewallOffProfiles?.Take(5).Select(x => Cut(x, 30)!).Where(x => x.Length > 0).ToList() is { Count: > 0 } off ? off : null,
            sec.BitLockerOn, Cut(sec.BitLockerStatus, 30)) : null,
        r.Hardware is { } hw ? new HardwareInfo(Cut(hw.Manufacturer, 80), Cut(hw.Model, 120), Cut(hw.SerialNumber, 80),
            Gb(hw.MemoryGb), Cut(hw.Cpu, 150), hw.OsInstalledAt, Cut(hw.BiosVersion, 80)) : null);

    public const int MaxDisks = 26;

    private static double? Gb(double? v) => v is { } x && double.IsFinite(x) && x >= 0 && x < 10_000_000 ? Math.Round(x, 1) : null;

    /// <summary>Grava a coleta (substitui a anterior da mesma máquina) e vincula ao equipamento.</summary>
    public static async Task<MachineInventory> IngestAsync(AppDb db, Guid tenantId, InventoryReport r, DateTimeOffset now, CancellationToken ct,
        NotificationQueue? notifications = null)
    {
        var host = InventoryRules.NormalizeHost(r.Hostname);
        var detail = ToDetail(r);
        var (pending, security, apps) = InventoryRules.Count(detail.Updates, detail.Apps);
        var ips = (r.Ips ?? []).Select(i => i.Trim()).Where(i => System.Net.IPAddress.TryParse(i, out _)).Distinct().Take(16).ToArray();

        var row = await db.MachineInventories.FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Hostname == host, ct);
        if (row is null)
        {
            row = new MachineInventory { TenantId = tenantId, Hostname = host };
            db.MachineInventories.Add(row);
        }
        row.Domain = Cut(r.Domain, 128);
        row.Ips = ips;
        row.OsLabel = Cut(InventoryRules.OsLabel(detail.Os), 120);
        row.OsBuild = detail.Os?.Build is { } b ? Cut(detail.Os.Version is { } v && !v.EndsWith(b) ? $"{v} (build {b})" : $"build {b}", 40) : Cut(detail.Os?.Version, 40);
        row.PendingCount = pending;
        row.SecurityCount = security;
        row.AppCount = apps;
        row.AppsAvailable = detail.Apps is not null;
        row.RebootPending = r.RebootPending == true;
        row.HasErrors = detail.Errors is { Count: > 0 };
        row.CollectorVersion = Cut(r.CollectorVersion, 20);
        row.CollectedAt = now;

        // Disco quase cheio: avisa ao entrar em alerta (90%+) e ao voltar (abaixo de 85%), não a cada coleta.
        // Coletor antigo (sem discos) não mexe no estado anterior.
        var before = row.DataJson is { Length: > 2 } ? ReadDetail(row).DisksAlerted ?? [] : [];
        var alerted = detail.Disks is null ? before : MachineHealth.NextAlerted(before, detail.Disks);
        detail = detail with { DisksAlerted = alerted.Count > 0 ? alerted : null };
        row.DataJson = JsonSerializer.Serialize(detail, JsonDefaults.Options);

        var devices = await db.Devices.AsNoTracking().Where(d => d.TenantId == tenantId)
            .Select(d => new DeviceRef(d.Id, d.Ip, d.Name)).ToListAsync(ct);
        // Sem correspondência agora (ex.: IP novo pelo DHCP): mantém o vínculo anterior se o equipamento ainda existe.
        row.DeviceId = Match(devices, host, row.Domain, ips)
            ?? (row.DeviceId is { } keep && devices.Any(d => d.Id == keep) ? keep : null);
        await db.SaveChangesAsync(ct);

        if (notifications is not null)
        {
            var cmp = StringComparer.OrdinalIgnoreCase;
            var nowFull = alerted.Except(before, cmp).ToList();
            var back = before.Except(alerted, cmp).ToList();
            if (nowFull.Count + back.Count > 0)
            {
                var dev = row.DeviceId is { } did
                    ? await db.Devices.AsNoTracking().Include(d => d.Site).FirstOrDefaultAsync(d => d.Id == did, ct) : null;
                var name = dev?.Name ?? host;
                var site = dev?.Site?.Name ?? "";
                foreach (var drive in nowFull)
                {
                    var disk = detail.Disks!.First(d => cmp.Equals(d.Drive, drive));
                    notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DiskFull, site, $"Disco quase cheio – {name}",
                        $"Disco {drive} com {MachineHealth.UsedPercent(disk):0.#}% usado ({disk.FreeGb:0.#} GB livres de {disk.SizeGb:0.#} GB).",
                        now, $"disk:{host}:{drive}", dev?.SiteId, AlertLevel.Warning));
                }
                foreach (var drive in back)
                {
                    var disk = detail.Disks?.FirstOrDefault(d => cmp.Equals(d.Drive, drive));
                    notifications.Enqueue(new NotifyEvent(tenantId, NotifyKind.DiskOk, site, $"Disco normalizado – {name}",
                        disk is null ? $"Disco {drive} não aparece mais na coleta."
                            : $"Disco {drive} com {MachineHealth.UsedPercent(disk):0.#}% usado ({disk.FreeGb:0.#} GB livres).",
                        now, $"disk:{host}:{drive}", dev?.SiteId, AlertLevel.Warning));
                }
            }
        }
        return row;
    }

    internal sealed record DeviceRef(Guid Id, string Ip, string Name);

    /// <summary>Equipamento da máquina: pelo IP (endereço cadastrado = um dos IPs da máquina); senão pelo nome.</summary>
    internal static Guid? Match(IReadOnlyList<DeviceRef> devices, string host, string? domain, IReadOnlyCollection<string> ips)
    {
        foreach (var d in devices)
            if (ips.Contains(d.Ip.Trim())) return d.Id;
        foreach (var d in devices)
            if (InventoryRules.NormalizeHost(d.Ip) == host && !System.Net.IPAddress.TryParse(d.Ip.Trim(), out _)) return d.Id;
        foreach (var d in devices)
            if (d.Name.Trim().Equals(host, StringComparison.OrdinalIgnoreCase)) return d.Id;
        return null;
    }

    /// <summary>Tenta vincular as máquinas "sem cadastro" (chamado quando equipamentos são criados/alterados).</summary>
    public static async Task RelinkAsync(AppDb db, Guid tenantId, CancellationToken ct = default)
    {
        var loose = await db.MachineInventories.Where(x => x.TenantId == tenantId && x.DeviceId == null).ToListAsync(ct);
        if (loose.Count == 0) return;
        var devices = await db.Devices.AsNoTracking().Where(d => d.TenantId == tenantId)
            .Select(d => new DeviceRef(d.Id, d.Ip, d.Name)).ToListAsync(ct);
        var changed = false;
        foreach (var m in loose)
            if (Match(devices, m.Hostname, m.Domain, m.Ips) is { } id) { m.DeviceId = id; changed = true; }
        if (changed) await db.SaveChangesAsync(ct);
    }

    public static InventorySummary Summary(MachineInventory m, DateTimeOffset now) =>
        new(m.OsLabel, m.OsBuild, m.PendingCount, m.SecurityCount, m.AppCount, m.RebootPending, m.CollectedAt,
            InventoryRules.IsStale(m.CollectedAt, now), m.HasErrors, m.AppsAvailable);

    public static InventoryDetail ReadDetail(MachineInventory m)
    {
        try { return JsonSerializer.Deserialize<InventoryDetail>(m.DataJson, JsonDefaults.Options) ?? Empty; }
        catch (JsonException) { return Empty; }
    }

    private static readonly InventoryDetail Empty = new(null, [], null, null, null, null, null);
}

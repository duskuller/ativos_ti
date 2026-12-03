using System.Text.RegularExpressions;
using Lextm.SharpSnmpLib;
using NetMap.Shared;

namespace NetMap.Agent.Snmp;

public interface IResourceProbe
{
    /// <summary>Lê CPU, memória e discos. Lança exceção se o equipamento não respondeu ou não informa nada disso.</summary>
    Task<ResourceUsage> ReadAsync(AgentDevice device, CancellationToken ct);
}

/// <summary>
/// CPU, memória e discos de servidores pela HOST-RESOURCES-MIB (RFC 2790), que o Windows (serviço SNMP) e o
/// net-snmp (Linux) informam:
/// <list type="bullet">
/// <item>CPU = média de hrProcessorLoad (uma linha por núcleo, % do último minuto).</item>
/// <item>hrStorageTable: memória = linhas do tipo hrStorageRam (usado/tamanho); discos = hrStorageFixedDisk.</item>
/// <item>Linux: o "Physical memory" do net-snmp conta buffers e cache como usados; se existem as linhas
/// "Memory buffers" e "Cached memory", elas são descontadas (senão todo Linux pareceria com memória cheia).</item>
/// <item>Linux: pontos de montagem do sistema (/run, /dev, /sys, /proc, /snap...) são ignorados — os pacotes
/// snap são imagens somente leitura sempre "100 % cheias".</item>
/// </list>
/// </summary>
public sealed partial class ResourceProbe(ISnmpClient snmp, TimeProvider time) : IResourceProbe
{
    public const string OidProcessorLoad = "1.3.6.1.2.1.25.3.3.1.2";
    public const string OidStorageEntry = "1.3.6.1.2.1.25.2.3.1";
    public const string TypeRam = "1.3.6.1.2.1.25.2.1.2";
    public const string TypeFixedDisk = "1.3.6.1.2.1.25.2.1.4";

    private const int ColType = 2, ColDescr = 3, ColUnits = 4, ColSize = 5, ColUsed = 6;

    private static readonly string[] IgnoredMountPrefixes = ["/run", "/dev", "/sys", "/proc", "/snap", "/var/lib/docker", "/var/snap"];

    public async Task<ResourceUsage> ReadAsync(AgentDevice device, CancellationToken ct)
    {
        if (device.Snmp is null) throw new InvalidOperationException("Servidor sem SNMP configurado");
        var target = new SnmpTarget(device.Ip, device.Snmp);

        var cpuTask = TryWalk(target, OidProcessorLoad, ct);
        var storageTask = TryWalk(target, OidStorageEntry, ct);
        var (cpuRows, cpuError) = await cpuTask;
        var (storageRows, storageError) = await storageTask;
        if (cpuRows is null && storageRows is null) throw cpuError ?? storageError!;

        var usage = Parse(cpuRows ?? [], storageRows ?? [], time.GetUtcNow());
        if (usage.CpuPercent is null && usage.MemoryPercent is null && (usage.Disks?.Count ?? 0) == 0)
            throw new InvalidOperationException("O equipamento não informa CPU/memória/disco por SNMP (HOST-RESOURCES-MIB)");
        return usage;
    }

    private async Task<(IReadOnlyList<Variable>? Rows, Exception? Error)> TryWalk(SnmpTarget target, string oid, CancellationToken ct)
    {
        try { return (await snmp.WalkAsync(target, oid, ct), null); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { return (null, ex); }
    }

    /// <summary>Monta a leitura a partir das linhas SNMP (público para testes).</summary>
    public static ResourceUsage Parse(IReadOnlyList<Variable> cpuRows, IReadOnlyList<Variable> storageRows, DateTimeOffset at)
    {
        var loads = cpuRows.Select(v => SnmpData.ToInt(v.Data)).Where(x => x is >= 0 and <= 100).Select(x => (double)x!.Value).ToList();
        double? cpu = loads.Count > 0 ? Math.Round(loads.Average(), 1) : null;

        // Tabela: OID = coluna.índice → agrupa por índice.
        var rows = new Dictionary<int, Dictionary<int, ISnmpData>>();
        var prefix = OidStorageEntry + ".";
        foreach (var v in storageRows)
        {
            var id = v.Id.ToString();
            if (!id.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var parts = id[prefix.Length..].Split('.');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var col) || !int.TryParse(parts[1], out var index)) continue;
            if (!rows.TryGetValue(index, out var row)) rows[index] = row = [];
            row[col] = v.Data;
        }

        long ramSize = 0, ramUsed = 0, buffers = 0, cached = 0;
        var disks = new List<DiskUsage>();
        foreach (var (_, row) in rows.OrderBy(r => r.Key))
        {
            var type = row.GetValueOrDefault(ColType)?.ToString();
            var descr = SnmpData.ToText(row.GetValueOrDefault(ColDescr)) ?? "";
            var units = ToLong(row.GetValueOrDefault(ColUnits)) ?? 0;
            var size = ToLong(row.GetValueOrDefault(ColSize)) ?? 0;
            var used = ToLong(row.GetValueOrDefault(ColUsed)) ?? 0;
            if (units <= 0) continue;

            if (type == TypeRam)
            {
                if (size <= 0) continue;
                ramSize += size * units;
                ramUsed += used * units;
            }
            else if (descr.Equals("Memory buffers", StringComparison.OrdinalIgnoreCase)) buffers += used * units;
            else if (descr.Equals("Cached memory", StringComparison.OrdinalIgnoreCase)) cached += used * units;
            else if (type == TypeFixedDisk && size > 0 && DiskName(descr) is { } name)
            {
                disks.Add(new DiskUsage(name,
                    Math.Round(Math.Clamp(100.0 * used / size, 0, 100), 1),
                    Math.Round(size * (double)units / 1e9, 1)));
            }
        }

        double? memory = null;
        if (ramSize > 0)
        {
            var realUsed = ramUsed - buffers - cached;
            if (realUsed < 0) realUsed = ramUsed;
            memory = Math.Round(Math.Clamp(100.0 * realUsed / ramSize, 0, 100), 1);
        }

        return new ResourceUsage(cpu, memory, disks.Count > 0 ? disks : null, at);
    }

    /// <summary>
    /// Nome curto do disco: Windows "C:\ Label:Sistema  Serial Number 1a2b" → "C:"; Linux = ponto de montagem
    /// ("/", "/var"). Null = ignorar (montagens do sistema, sem nome).
    /// </summary>
    public static string? DiskName(string? descr)
    {
        var d = (descr ?? "").Trim();
        if (d.Length == 0) return null;
        var win = WindowsDrive().Match(d);
        if (win.Success) return win.Groups[1].Value.ToUpperInvariant();
        if (d.StartsWith('/'))
        {
            if (IgnoredMountPrefixes.Any(p => d == p || d.StartsWith(p + "/", StringComparison.Ordinal))) return null;
            return d.Length <= 80 ? d : d[..80];
        }
        return d.Length <= 40 ? d : d[..40];
    }

    [GeneratedRegex(@"^([A-Za-z]:)(\\|$|\s)")]
    private static partial Regex WindowsDrive();

    /// <summary>Integer32 da HOST-RESOURCES-MIB: alguns agentes estouram para negativo em discos grandes — lê como sem sinal.</summary>
    private static long? ToLong(ISnmpData? d) => d switch
    {
        Integer32 i => i.ToInt32() is var v && v < 0 ? v + 4294967296L : v,
        Gauge32 g => g.ToUInt32(),
        Counter32 c => c.ToUInt32(),
        _ => null,
    };
}

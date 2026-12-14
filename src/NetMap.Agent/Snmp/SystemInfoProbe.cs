using Lextm.SharpSnmpLib;
using NetMap.Shared;

namespace NetMap.Agent.Snmp;

/// <summary>Leitura de sistema: descrição, modelo, firmware e há quanto tempo o equipamento está ligado (segundos).</summary>
public sealed record SystemReading(string? Description, string? Model, string? Firmware, long? UptimeSeconds);

public interface ISystemInfoProbe
{
    /// <summary>Lança exceção se o equipamento não respondeu ao SNMP.</summary>
    Task<SystemReading> ReadAsync(AgentDevice device, CancellationToken ct);
}

/// <summary>
/// SNMP de sistema, padrão em switches, antenas, roteadores e afins:
/// <list type="bullet">
/// <item>sysDescr (texto do fabricante, normalmente com a versão do firmware).</item>
/// <item>Tempo ligado: o maior entre sysUpTime (tempo do serviço SNMP), hrSystemUptime (tempo do sistema) e
/// snmpEngineTime (segundos; não volta a zero aos 497 dias como os TimeTicks).</item>
/// <item>ENTITY-MIB: primeiro modelo (entPhysicalModelName) e versão de software (entPhysicalSoftwareRev) informados.</item>
/// </list>
/// </summary>
public sealed class SystemInfoProbe(ISnmpClient snmp) : ISystemInfoProbe
{
    public const string SysDescr = "1.3.6.1.2.1.1.1.0";
    public const string SysUpTime = "1.3.6.1.2.1.1.3.0";
    public const string HrSystemUptime = "1.3.6.1.2.1.25.1.1.0";
    public const string SnmpEngineTime = "1.3.6.1.6.3.10.2.1.3.0";
    public const string EntModelName = "1.3.6.1.2.1.47.1.1.1.1.13";
    public const string EntSoftwareRev = "1.3.6.1.2.1.47.1.1.1.1.10";

    public async Task<SystemReading> ReadAsync(AgentDevice device, CancellationToken ct)
    {
        if (device.Snmp is null) throw new InvalidOperationException("Equipamento sem SNMP configurado");
        var target = new SnmpTarget(device.Ip, device.Snmp);
        // A 1ª leitura lança exceção se não respondeu; as outras só faltam se o OID não existe.
        var descr = Clean(SnmpData.ToText(await snmp.GetAsync(target, SysDescr, ct)), 300);
        long? uptime = null;
        foreach (var (oid, seconds) in new[] { (SysUpTime, false), (HrSystemUptime, false), (SnmpEngineTime, true) })
        {
            var v = await TryGetAsync(target, oid, ct);
            long? s = v switch
            {
                TimeTicks t => t.ToUInt32() / 100,
                Integer32 i when seconds && i.ToInt32() >= 0 => i.ToInt32(),
                _ => null,
            };
            if (s is > 0 && (uptime is null || s > uptime)) uptime = s;
        }
        var model = Clean(await FirstTextAsync(target, EntModelName, ct), 120);
        var firmware = Clean(await FirstTextAsync(target, EntSoftwareRev, ct), 120);
        return new SystemReading(descr, model, firmware, uptime);
    }

    private async Task<ISnmpData?> TryGetAsync(SnmpTarget target, string oid, CancellationToken ct)
    {
        try { var v = await snmp.GetAsync(target, oid, ct); return SnmpData.IsMissing(v) ? null : v; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return null; } // um OID que falha não invalida o resto
    }

    private async Task<string?> FirstTextAsync(SnmpTarget target, string root, CancellationToken ct)
    {
        try
        {
            var rows = await snmp.WalkAsync(target, root, ct);
            return rows.OrderBy(SnmpData.LastIndex).Select(r => SnmpData.ToText(r.Data)).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    private static string? Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length <= max ? s : s[..max];
    }
}

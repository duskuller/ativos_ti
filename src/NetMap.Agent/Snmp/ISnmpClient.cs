using Lextm.SharpSnmpLib;
using NetMap.Shared;

namespace NetMap.Agent.Snmp;

/// <summary>Equipamento a consultar por SNMP.</summary>
public sealed record SnmpTarget(string Host, SnmpSettings Settings);

/// <summary>Camada fina sobre o SharpSnmpLib (interface para poder simular nos testes).</summary>
public interface ISnmpClient
{
    /// <summary>GET de um OID. Retorna null se o equipamento não tem esse OID (noSuchObject/noSuchName).
    /// Lança exceção se o equipamento não respondeu.</summary>
    Task<ISnmpData?> GetAsync(SnmpTarget target, string oid, CancellationToken ct);

    /// <summary>Percorre uma subárvore (GETNEXT). Lança exceção se o equipamento não respondeu.</summary>
    Task<IReadOnlyList<Variable>> WalkAsync(SnmpTarget target, string rootOid, CancellationToken ct);
}

public static class SnmpData
{
    public static bool IsMissing(ISnmpData? d) =>
        d is null || d.TypeCode is SnmpType.NoSuchInstance or SnmpType.NoSuchObject or SnmpType.EndOfMibView or SnmpType.Null;

    /// <summary>Último número do OID (o índice da linha numa tabela).</summary>
    public static int LastIndex(Variable v) => (int)v.Id.ToNumerical()[^1];

    public static int? ToInt(ISnmpData? d) => d switch
    {
        Integer32 i => i.ToInt32(),
        Gauge32 g => (int)Math.Min(g.ToUInt32(), int.MaxValue),
        Counter32 c => (int)Math.Min(c.ToUInt32(), int.MaxValue),
        _ => null,
    };

    public static string? ToText(ISnmpData? d) => d is OctetString s ? s.ToString().TrimEnd('\0', ' ') : null;
}

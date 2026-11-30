namespace NetMap.Shared;

// Protocolo entre o agente coletor e o servidor.
// O agente se autentica com o cabeçalho "X-Agent-Key".

/// <summary>GET /api/agent/config — o que o agente deve monitorar.</summary>
public sealed record AgentConfig(
    int CheckIntervalSeconds,
    int FailuresToDown,
    int SuccessesToUp,
    int PrinterSnmpIntervalSeconds,
    double DegradedLossPercent,
    int DegradedLatencyMs,
    IReadOnlyList<AgentDevice> Devices);

public sealed record AgentDevice(
    Guid Id,
    string Name,
    string Ip,
    DeviceCategory Category,
    CheckMethod Method,
    int? TcpPort,
    bool IsGateway,
    SnmpSettings? Snmp,
    /// <summary>Switch onde o equipamento está ligado (para diagnóstico de cabo/porta).</summary>
    UplinkPort? Uplink);

public sealed record SnmpSettings(string Community, int Version = 2, int Port = 161);

/// <summary>Porta de switch: <paramref name="Port"/> pode ser o número (ifIndex) ou o nome (ex.: Gi1/0/12).</summary>
public sealed record UplinkPort(string SwitchIp, SnmpSettings Snmp, string Port, string SwitchName);

/// <summary>POST /api/agent/report — mudanças (e, no heartbeat, o snapshot completo).</summary>
public sealed record AgentReport(
    string AgentVersion,
    bool IsFullSnapshot,
    IReadOnlyList<DeviceReading> Readings);

public sealed record DeviceReading(
    Guid DeviceId,
    DeviceStatus Status,
    string? Reason,
    double? LatencyMs,
    double? LossPercent,
    DateTimeOffset Since,
    DeviceDetails? Details);

/// <summary>Informações extras obtidas por SNMP.</summary>
public sealed record DeviceDetails(
    IReadOnlyList<string>? PrinterAlerts = null,
    IReadOnlyList<SupplyLevel>? Supplies = null,
    string? PortDiagnosis = null);

public sealed record SupplyLevel(string Name, int? Percent);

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
    IReadOnlyList<AgentDevice> Devices,
    /// <summary>Varreduras de rede pedidas na tela (campo opcional: agentes antigos ignoram).</summary>
    IReadOnlyList<ScanRequest>? Scans = null,
    /// <summary>De quanto em quanto tempo ler por SNMP o tempo ligado e o firmware (1.1.13+; null = não ler).</summary>
    int? SystemInfoIntervalSeconds = null);

/// <summary>Pedido de varredura: uma faixa (CIDR, ex.: 10.2.1.0/24) ou um único IP.</summary>
public sealed record ScanRequest(Guid Id, string Target, IReadOnlyList<int> Ports, SnmpSettings? Snmp);

/// <summary>POST /api/agent/scans/{id} — resultado (parcial ou final) de uma varredura.</summary>
public sealed record ScanReport(bool Completed, int Scanned, int Total, string? Error, IReadOnlyList<DiscoveredHost> Hosts);

public sealed record DiscoveredHost(
    string Ip,
    string? Hostname,
    double? LatencyMs,
    IReadOnlyList<int> OpenPorts,
    string? SnmpSysName,
    string? SnmpSysDescr,
    DeviceCategory SuggestedCategory,
    // Acrescentado na 1.1.4 (opcional: agentes antigos não enviam → null). Respondeu ao ping?
    bool? Pinged = null);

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
    UplinkPort? Uplink,
    /// <summary>Serviços (portas TCP) a verificar além do ping — servidores (campo opcional).</summary>
    IReadOnlyList<ServiceCheck>? Services = null,
    /// <summary>Ler CPU, memória e disco por SNMP e comparar com os limites (campo opcional).</summary>
    ResourceLimits? Resources = null,
    /// <summary>Leitura especial por SNMP: nobreak (UPS-MIB) ou sensor de temperatura (campo opcional).</summary>
    SensorSettings? Sensor = null,
    /// <summary>Links (1.1.18+): ler o tráfego desta porta do roteador/firewall por SNMP (campo opcional).</summary>
    TrafficSource? Traffic = null,
    /// <summary>1.1.18+: enviar de hora em hora a lista de portas (interfaces) para a tela escolher a porta do link.</summary>
    bool ListInterfaces = false);

/// <summary>Onde ler o tráfego de um link: equipamento com SNMP (roteador/firewall) e a porta ligada à operadora
/// (nome como "port2"/"ether1"/"Gi0/1" ou o número ifIndex).</summary>
public sealed record TrafficSource(string Host, SnmpSettings Snmp, string Interface);

/// <summary>POST /api/agent/interfaces (1.1.18+) — portas lidas por SNMP de cada equipamento.</summary>
public sealed record InterfaceReport(IReadOnlyList<DeviceInterfaces> Devices);

public sealed record DeviceInterfaces(Guid DeviceId, IReadOnlyList<NetInterface> Interfaces);

/// <summary>Uma porta (IF-MIB): ifIndex, nome (ifName ou ifDescr), descrição dada pelo administrador (ifAlias),
/// velocidade (Mb/s) e se está conectada (ifOperStatus = up).</summary>
public sealed record NetInterface(int Index, string Name, string? Alias = null, double? SpeedMbps = null, bool? Up = null);

public enum SensorKind { Ups = 0, Temperature = 1 }

/// <summary>
/// Nobreak: lê UPS-MIB (RFC 1628) — na bateria, carga e autonomia; <see cref="WarnBelow"/> = carga (%) que gera atenção.
/// Temperatura: lê o <see cref="Oid"/> informado (valor ÷ <see cref="Divisor"/> = °C); atenção ≥ <see cref="WarnAbove"/>, crítico ≥ <see cref="CriticalAbove"/>.
/// </summary>
public sealed record SensorSettings(SensorKind Kind, string? Oid = null, double Divisor = 1, double? WarnAbove = null,
    double? CriticalAbove = null, double? WarnBelow = null);

/// <summary>Serviço de um servidor: nome amigável e porta TCP (ex.: "SQL Server", 1433).</summary>
public sealed record ServiceCheck(string Name, int Port);

/// <summary>Limites (%) acima dos quais o servidor fica em atenção.</summary>
public sealed record ResourceLimits(int CpuPercent = 90, int MemoryPercent = 90, int DiskPercent = 90);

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
    string? PortDiagnosis = null,
    IReadOnlyList<ServiceStatus>? Services = null,
    ResourceUsage? Resources = null,
    PowerStatus? Power = null,
    double? TemperatureC = null,
    /// <summary>Descrição, modelo, firmware e última reinicialização lidos por SNMP (agente 1.1.13+).</summary>
    DeviceSystemInfo? System = null,
    /// <summary>Tráfego do link na última medição (agente 1.1.18+).</summary>
    LinkTraffic? Traffic = null);

/// <summary>Tráfego médio entre duas leituras dos contadores da porta: entrada (download) e saída (upload) em Mb/s,
/// velocidade da porta (ifHighSpeed) e nome da porta lida. <see cref="At"/> = hora da medição.</summary>
public sealed record LinkTraffic(double InMbps, double OutMbps, double? SpeedMbps, string? Interface, DateTimeOffset At);

/// <summary>
/// SNMP de sistema: sysDescr, modelo e firmware (ENTITY-MIB, quando existe) e quando o equipamento ligou
/// (agora − o maior entre sysUpTime, hrSystemUptime e snmpEngineTime).
/// </summary>
public sealed record DeviceSystemInfo(string? Description = null, string? Model = null, string? Firmware = null,
    DateTimeOffset? BootAt = null);

/// <summary>Nobreak (UPS-MIB): na bateria, estado da bateria, carga (%) e autonomia (min).</summary>
public sealed record PowerStatus(bool OnBattery, string BatteryStatus, int? ChargePercent, int? MinutesRemaining, int? SecondsOnBattery);

public sealed record ServiceStatus(string Name, int Port, bool Up, double? LatencyMs);

/// <summary>Uso de recursos lido por SNMP (HOST-RESOURCES-MIB).</summary>
public sealed record ResourceUsage(double? CpuPercent, double? MemoryPercent, IReadOnlyList<DiskUsage>? Disks, DateTimeOffset At);

public sealed record DiskUsage(string Name, double Percent, double? TotalGb);

public sealed record SupplyLevel(string Name, int? Percent);

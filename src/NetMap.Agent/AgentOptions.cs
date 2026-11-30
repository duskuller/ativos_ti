namespace NetMap.Agent;

/// <summary>Seção "Agent" do appsettings.json.</summary>
public sealed class AgentOptions
{
    public const string Section = "Agent";

    /// <summary>Endereço do servidor NetMap, ex.: https://netmap.empresa.local</summary>
    public string ServerUrl { get; set; } = "";

    /// <summary>Chave do agente (enviada no cabeçalho X-Agent-Key).</summary>
    public string Key { get; set; } = "";

    /// <summary>Máximo de checagens simultâneas.</summary>
    public int MaxParallelChecks { get; set; } = 64;

    /// <summary>Aceita certificado inválido/autoassinado (IIS interno). Use só em rede interna.</summary>
    public bool IgnoreTlsErrors { get; set; }

    public int PingTimeoutMs { get; set; } = 1500;
    public int TcpTimeoutMs { get; set; } = 2000;
    public int SnmpTimeoutMs { get; set; } = 2000;

    /// <summary>Intervalo do download da configuração e do snapshot completo (heartbeat).</summary>
    public int ConfigIntervalSeconds { get; set; } = 30;
    public int SnapshotIntervalSeconds { get; set; } = 30;

    /// <summary>Intervalo para refazer o diagnóstico da porta do switch enquanto o equipamento está DOWN.</summary>
    public int PortDiagnosisIntervalSeconds { get; set; } = 60;
}

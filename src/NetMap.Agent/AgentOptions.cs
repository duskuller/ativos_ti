namespace NetMap.Agent;

/// <summary>Seção "Agent" do appsettings.json.</summary>
public sealed class AgentOptions
{
    public const string Section = "Agent";

    /// <summary>Endereço do servidor Ativos TI, ex.: https://ativosti.empresa.local</summary>
    public string ServerUrl { get; set; } = "";

    /// <summary>Chave do agente (enviada no cabeçalho X-Agent-Key).</summary>
    public string Key { get; set; } = "";

    /// <summary>
    /// Máximo de testes simultâneos. Ping/TCP são assíncronos (não prendem threads), então valores altos são
    /// baratos. Regra prática: equipamentos ÷ 10, mínimo 64 (ex.: 2000 equipamentos → 200).
    /// </summary>
    public int MaxParallelChecks { get; set; } = 128;

    /// <summary>Aceita certificado inválido/autoassinado (IIS interno). Use só em rede interna.</summary>
    public bool IgnoreTlsErrors { get; set; }

    /// <summary>Tempo de espera de cada ping. 2 s cobre links de satélite/4G (600–900 ms) com folga.</summary>
    public int PingTimeoutMs { get; set; } = 2000;

    /// <summary>Pings por teste (1–3). Com 2, um pacote perdido isolado não conta como falha.</summary>
    public int PingAttempts { get; set; } = 2;

    /// <summary>Se o ping não voltou nesse tempo, manda o próximo (o anterior ainda vale se chegar).</summary>
    public int PingRetryAfterMs { get; set; } = 1000;

    public int TcpTimeoutMs { get; set; } = 1500;

    /// <summary>Porta TCP "recusada" prova que o equipamento está ligado (conta como no ar). Desligue (false)
    /// se um firewall no caminho responde "recusado" no lugar dos equipamentos.</summary>
    public bool TcpRefusedMeansUp { get; set; } = true;

    /// <summary>Tempo de espera de cada pedido SNMP (UDP).</summary>
    public int SnmpTimeoutMs { get; set; } = 2000;

    /// <summary>Repetições de um pedido SNMP sem resposta (UDP perde pacotes em VPN).</summary>
    public int SnmpRetries { get; set; } = 1;

    /// <summary>Linhas por pedido GETBULK (SNMP v2c) ao ler tabelas. 10 mantém a resposta abaixo do MTU de VPN.</summary>
    public int SnmpMaxRepetitions { get; set; } = 10;

    /// <summary>Intervalo do download da configuração e do snapshot completo (heartbeat).</summary>
    public int ConfigIntervalSeconds { get; set; } = 30;
    public int SnapshotIntervalSeconds { get; set; } = 30;

    /// <summary>Intervalo para refazer o diagnóstico da porta do switch enquanto o equipamento está DOWN.</summary>
    public int PortDiagnosisIntervalSeconds { get; set; } = 60;
}

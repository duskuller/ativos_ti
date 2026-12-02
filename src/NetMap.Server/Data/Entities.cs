using NetMap.Shared;

namespace NetMap.Server.Data;

/// <summary>Empresa cliente. Na fase 1 existe apenas uma; no SaaS, uma por cliente.</summary>
public class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    /// <summary>Chave do link do modo TV (/tv?k=...).</summary>
    public string TvToken { get; set; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Tipos de equipamento que a empresa escolheu NÃO monitorar (nomes do enum DeviceCategory).</summary>
    public string[] DisabledCategories { get; set; } = [];
}

/// <summary>Grupo de equipamentos criado pela empresa (ex.: "Catracas", "Relógios de ponto").</summary>
public class DeviceGroup : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "box";
    /// <summary>Desmarcado = os equipamentos do grupo não são verificados nem aparecem no painel.</summary>
    public bool Monitored { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public interface ITenantOwned
{
    Guid TenantId { get; set; }
}

public enum UserRole { Admin = 0, Viewer = 1 }

public class User : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    /// <summary>Muda a cada troca de senha: sessões abertas com o valor antigo são encerradas.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>Obriga a trocar a senha no próximo acesso (ex.: senha inicial definida na instalação).</summary>
    public bool MustChangePassword { get; set; }
}

/// <summary>Unidade (matriz ou filial).</summary>
public class Site : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Address { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public bool IsHeadquarters { get; set; }
    /// <summary>Equipamento "porta de entrada" (roteador/firewall/link) da unidade.</summary>
    public Guid? GatewayDeviceId { get; set; }
    public string? ZabbixGroupId { get; set; }
    public List<Device> Devices { get; set; } = [];
}

public class Device : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid SiteId { get; set; }
    public Site? Site { get; set; }
    public string Name { get; set; } = "";
    public string? Sector { get; set; }
    public string Ip { get; set; } = "";
    public DeviceCategory Category { get; set; }
    public CheckMethod Method { get; set; } = CheckMethod.Auto;
    public int? TcpPort { get; set; }
    /// <summary>Gera aviso por e-mail/Teams quando cai.</summary>
    public bool IsCritical { get; set; }
    public bool Enabled { get; set; } = true;
    public bool SnmpEnabled { get; set; }
    public string? SnmpCommunity { get; set; }
    public int SnmpVersion { get; set; } = 2;
    /// <summary>Switch onde este equipamento está ligado.</summary>
    public Guid? UplinkSwitchId { get; set; }
    /// <summary>Porta do switch: número (ifIndex) ou nome (ex.: Gi1/0/12).</summary>
    public string? UplinkPort { get; set; }
    public string? ZabbixHostId { get; set; }
    /// <summary>Grupo personalizado (opcional). Quando definido, o painel mostra o equipamento nesse grupo.</summary>
    public Guid? GroupId { get; set; }
    public DeviceGroup? Group { get; set; }
    public DeviceState? State { get; set; }
}

/// <summary>Estado atual do equipamento (uma linha por equipamento).</summary>
public class DeviceState : ITenantOwned
{
    public Guid DeviceId { get; set; }
    public Guid TenantId { get; set; }
    public DeviceStatus Status { get; set; }
    public string? Reason { get; set; }
    public double? LatencyMs { get; set; }
    public double? LossPercent { get; set; }
    public DateTimeOffset Since { get; set; }
    public DateTimeOffset LastUpdate { get; set; }
    /// <summary>JSON com detalhes SNMP (alertas de impressora, toner, diagnóstico de porta).</summary>
    public string? DetailsJson { get; set; }
}

/// <summary>Histórico de quedas/problemas.</summary>
public class Outage : ITenantOwned
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid DeviceId { get; set; }
    public Guid SiteId { get; set; }
    public DeviceStatus Status { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
}

public class Agent : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public string KeyHash { get; set; } = "";
    public string KeyPrefix { get; set; } = "";
    public DateTimeOffset? LastSeen { get; set; }
    public string? Version { get; set; }
    /// <summary>Usado pelo vigia para avisar só uma vez quando o agente para.</summary>
    public bool MarkedOffline { get; set; }
}

public enum ChannelType { Email = 0, Teams = 1 }

public class NotificationChannel : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public ChannelType Type { get; set; }
    public string Name { get; set; } = "";
    /// <summary>E-mail: destinatários separados por vírgula. Teams: URL do webhook do Workflow.</summary>
    public string Target { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

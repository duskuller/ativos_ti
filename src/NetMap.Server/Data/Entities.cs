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
    /// <summary>Logotipo da empresa (PNG, JPEG ou WebP, até 512 KB).</summary>
    public byte[]? LogoBytes { get; set; }
    public string? LogoContentType { get; set; }
    public DateTimeOffset? LogoUpdatedAt { get; set; }
    /// <summary>Servidor de e-mail configurado na tela (vazio = usa o do appsettings).</summary>
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public string? SmtpUser { get; set; }
    public string? SmtpPasswordProtected { get; set; }
    public string? SmtpFrom { get; set; }
    /// <summary>Antigo (antes de <see cref="SmtpSecurity"/>): true = STARTTLS. Mantido para dados já gravados.</summary>
    public bool SmtpUseStartTls { get; set; } = true;
    /// <summary>Criptografia da conexão SMTP. Null = gravado antes da opção existir (deduzido de SmtpUseStartTls + porta).</summary>
    public SmtpSecurity? SmtpSecurity { get; set; }
    /// <summary>Chave do coletor de SO/atualizações (instalado em cada PC). Só o hash; separada da chave do agente.</summary>
    public string? CollectorKeyHash { get; set; }
    public string? CollectorKeyPrefix { get; set; }
    public DateTimeOffset? CollectorKeyCreatedAt { get; set; }
    /// <summary>Chave dos instaladores do acesso remoto nos PCs (atr_..., só o hash).</summary>
    public string? RemoteKeyHash { get; set; }
    public string? RemoteKeyPrefix { get; set; }
    public DateTimeOffset? RemoteKeyCreatedAt { get; set; }
    /// <summary>Grupo de dispositivos desta empresa no MeshCentral (id sem o prefixo "mesh//").</summary>
    public string? MeshGroupId { get; set; }
}

/// <summary>Criptografia da conexão com o servidor de e-mail. Nunca há "automático" (que poderia cair para texto puro).</summary>
public enum SmtpSecurity
{
    /// <summary>STARTTLS obrigatório (porta 587). Padrão.</summary>
    StartTls = 0,
    /// <summary>TLS desde a conexão (porta 465).</summary>
    SslOnConnect = 1,
    /// <summary>Sem criptografia (só se o admin escolher explicitamente; ex.: relay interno na porta 25).</summary>
    None = 2,
}

/// <summary>Login pelo Active Directory (LDAP). Uma configuração por empresa.</summary>
public class DirectorySettings : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public bool Enabled { get; set; }
    /// <summary>Servidor do AD (controlador de domínio), ex.: dc01.empresa.local.</summary>
    public string Host { get; set; } = "";
    /// <summary>Padrão LDAPS 636: na 389 sem SSL a senha dos usuários trafega sem criptografia até o AD.</summary>
    public int Port { get; set; } = 636;
    /// <summary>LDAPS (porta 636). Padrão ligado.</summary>
    public bool UseSsl { get; set; } = true;
    /// <summary>Domínio DNS, ex.: empresa.local (usado em joao@empresa.local).</summary>
    public string Domain { get; set; } = "";
    /// <summary>Nome NetBIOS do domínio, ex.: EMPRESA (usado em EMPRESA\joao).</summary>
    public string? NetbiosName { get; set; }
    /// <summary>Onde procurar os usuários, ex.: DC=empresa,DC=local. Vazio = calculado a partir do domínio.</summary>
    public string? BaseDn { get; set; }
    /// <summary>Grupo do AD cujos membros entram como Administrador (nome ou DN).</summary>
    public string? AdminGroup { get; set; }
    /// <summary>Grupo do AD que pode entrar só para visualizar. Vazio = qualquer usuário do domínio entra como visualização.</summary>
    public string? ViewerGroup { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum ScanStatus { Pending = 0, Running = 1, Done = 2, Failed = 3 }

/// <summary>Varredura de rede pedida na tela e executada pelo agente.</summary>
public class ScanJob : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid SiteId { get; set; }
    public string Target { get; set; } = "";
    public ScanStatus Status { get; set; }
    public int Scanned { get; set; }
    public int Total { get; set; }
    public string? Error { get; set; }
    /// <summary>JSON com a lista de DiscoveredHost.</summary>
    public string? ResultsJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public Guid? RequestedBy { get; set; }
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

/// <summary>Nome que a empresa deu a um tipo padrão (ex.: "Impressoras" → "Impressoras térmicas").</summary>
public class CategoryLabel : ITenantOwned
{
    public Guid TenantId { get; set; }
    public DeviceCategory Category { get; set; }
    public string Label { get; set; } = "";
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
    /// <summary>Local (senha no Ativos TI) ou Directory (entra com o usuário do AD).</summary>
    public UserSource Source { get; set; }
    /// <summary>Login do AD (sAMAccountName), quando Source = Directory.</summary>
    public string? Username { get; set; }
    /// <summary>Desativado = não entra e as sessões abertas caem.</summary>
    public bool Active { get; set; } = true;
    public DateTimeOffset? LastLoginAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum UserSource { Local = 0, Directory = 1 }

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
    /// <summary>
    /// Antigo "porta de entrada" (antes de <see cref="Device.IsLink"/>). Só leitura de compatibilidade: a migration
    /// OperadorasMultiLink converteu em IsLink. Será removido numa versão futura.
    /// </summary>
    public Guid? GatewayDeviceId { get; set; }
    public string? ZabbixGroupId { get; set; }
    /// <summary>
    /// Antigo texto livre "operadora do link" (antes do cadastro <see cref="Data.LinkProvider"/>). Usado só como
    /// reserva quando o link não tem operadora cadastrada. Será removido numa versão futura.
    /// </summary>
    public string? LinkProvider { get; set; }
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
    /// <summary>Servidores: ler CPU, memória e disco por SNMP e avisar acima dos limites.</summary>
    public bool MonitorResources { get; set; }
    public int CpuLimit { get; set; } = 90;
    public int MemoryLimit { get; set; } = 90;
    public int DiskLimit { get; set; } = 90;
    /// <summary>Nobreak: carga (%) abaixo da qual fica em atenção.</summary>
    public int UpsWarnBelowPercent { get; set; } = 30;
    /// <summary>Sensor de temperatura: OID SNMP lido, divisor (valor ÷ divisor = °C) e limites.</summary>
    public string? SensorOid { get; set; }
    public double SensorDivisor { get; set; } = 1;
    public double TempWarnAbove { get; set; } = 32;
    public double TempCriticalAbove { get; set; } = 40;
    /// <summary>Serviços (portas TCP) verificados além do ping.</summary>
    public List<DeviceService> Services { get; set; } = [];
    public DeviceGroup? Group { get; set; }
    public DeviceState? State { get; set; }
    /// <summary>Este equipamento é um link (porta de entrada) da filial. Uma filial pode ter vários (principal/backup).</summary>
    /// <summary>Pode ficar desligado (ex.: notebook): "Fora" vira "Desligado" (cinza), sem aviso e sem incidente de SLA.
    /// Não vale para links.</summary>
    public bool MayBeOff { get; set; }
    public bool IsLink { get; set; }
    /// <summary>
    /// Quando o equipamento virou link (null = desde sempre: links que já existiam antes desta coluna). Antes disso ele
    /// não segura a filial no relatório de SLA nem conta para a operadora. Volta a null quando deixa de ser link.
    /// </summary>
    public DateTimeOffset? LinkSince { get; set; }
    /// <summary>Operadora do link (cadastro de operadoras). Só faz sentido com <see cref="IsLink"/>.</summary>
    public Guid? LinkProviderId { get; set; }
    public LinkProvider? LinkProvider { get; set; }
    /// <summary>Papel do link: principal ou backup (só cadastro; não indica por onde passa o tráfego).</summary>
    public LinkRole LinkRole { get; set; } = LinkRole.Primary;
    /// <summary>Designação do circuito na operadora.</summary>
    public string? CircuitId { get; set; }
    /// <summary>Velocidade contratada, em Mbps.</summary>
    public int? BandwidthMbps { get; set; }
    /// <summary>Links: equipamento com SNMP onde ler o tráfego (roteador/firewall); null = o próprio link.</summary>
    public Guid? TrafficDeviceId { get; set; }
    /// <summary>Links: porta desse equipamento ligada à operadora (nome ou ifIndex). Vazio = não mede tráfego.</summary>
    public string? TrafficInterface { get; set; }
    /// <summary>Número de série (cadastro; garantias).</summary>
    public string? SerialNumber { get; set; }
    /// <summary>Garantia/suporte do fabricante até esta data (aviso com 60, 30 e 7 dias e no vencimento).</summary>
    public DateOnly? WarrantyUntil { get; set; }
    /// <summary>Último marco de aviso de garantia já enviado (60/30/7/0). Volta a null quando a data muda.</summary>
    public int? WarrantyAlertStage { get; set; }
    /// <summary>Antenas: planta onde a antena foi posicionada e a posição (0 a 1 da largura/altura).</summary>
    public Guid? FloorPlanId { get; set; }
    public double? PlanX { get; set; }
    public double? PlanY { get; set; }
    /// <summary>Antenas: acima de quantos aparelhos fica laranja / vermelha (null = padrão 20/40).</summary>
    public int? WifiWarnAbove { get; set; }
    public int? WifiFullAbove { get; set; }
}

/// <summary>Planta (andar) de uma filial, para o mapa de calor das antenas. PDF vira imagem na tela antes de enviar.</summary>
public class FloorPlan : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid SiteId { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public string ContentType { get; set; } = "image/png";
    public byte[] Image { get; set; } = [];
    public int Width { get; set; }
    public int Height { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Integração com o ExtremeCloud IQ (uma por empresa): chave da API guardada cifrada.</summary>
public class WifiSettings : ITenantOwned
{
    public Guid TenantId { get; set; }
    public bool Enabled { get; set; }
    public string ApiUrl { get; set; } = "https://api.extremecloudiq.com";
    /// <summary>Chave da API cifrada com <c>SecretBox</c>.</summary>
    public string? TokenProtected { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
    public DateTimeOffset? LastOkAt { get; set; }
    public string? LastError { get; set; }
    public int ApsFound { get; set; }
    public int ApsMatched { get; set; }
    /// <summary>Antenas do ExtremeCloud IQ sem equipamento correspondente (JSON de <c>XiqAp[]</c>).</summary>
    public string? UnmatchedJson { get; set; }
}

/// <summary>Aparelhos conectados por antena em blocos de 5 minutos (horário de pico, régua de horas; 90 dias).</summary>
public class WifiClientSample : ITenantOwned
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid DeviceId { get; set; }
    public DateTimeOffset BucketStart { get; set; }
    public double Clients { get; set; }
    public int MaxClients { get; set; }
    public int Samples { get; set; }
}

/// <summary>
/// Janela de manutenção programada: filial inteira (<see cref="SiteId"/>) ou um equipamento (<see cref="DeviceId"/>).
/// Enquanto ativa, quedas não geram aviso nem incidente de SLA e o painel mostra "Em manutenção".
/// </summary>
public class MaintenanceWindow : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid? SiteId { get; set; }
    public Guid? DeviceId { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public string Reason { get; set; } = "";
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>O fim já foi tratado (quem continuou fora ganhou aviso e incidente de SLA).</summary>
    public bool EndProcessed { get; set; }
}

/// <summary>Licença/assinatura com vencimento (antivírus, Microsoft 365, firewall...). Aviso antes de vencer.</summary>
public class SoftwareLicense : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public string? Vendor { get; set; }
    public int? Quantity { get; set; }
    public DateOnly ExpiresAt { get; set; }
    public string? Notes { get; set; }
    /// <summary>Último marco de aviso já enviado (60/30/7/0). Volta a null quando a data muda.</summary>
    public int? AlertStage { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Operadora de link (cadastro por empresa: contato de suporte e contrato).</summary>
public class LinkProvider : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public string? SupportPhone { get; set; }
    public string? SupportEmail { get; set; }
    public string? ContractNumber { get; set; }
    /// <summary>Prazo de reparo do contrato, em horas (opcional).</summary>
    public double? ContractRepairHours { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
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
    // Última leitura SNMP de sistema (switches, antenas...): fica gravada mesmo se o equipamento cair
    // ou se os próximos envios vierem sem ela (a leitura é de hora em hora).
    public string? SysDescription { get; set; }
    public string? SysModel { get; set; }
    public string? Firmware { get; set; }
    public DateTimeOffset? BootAt { get; set; }
    public DateTimeOffset? SysInfoAt { get; set; }
    // Tráfego do link (última medição) e o aviso "link quase cheio".
    public double? TrafficInMbps { get; set; }
    public double? TrafficOutMbps { get; set; }
    public DateTimeOffset? TrafficAt { get; set; }
    public DateTimeOffset? TrafficAboveSince { get; set; }
    public bool TrafficFull { get; set; }
    /// <summary>Portas lidas por SNMP (JSON de <c>NetInterface[]</c>), para escolher a porta do link na tela.</summary>
    public string? InterfacesJson { get; set; }
    public DateTimeOffset? InterfacesAt { get; set; }
    // Antenas (ExtremeCloud IQ): aparelhos conectados agora e se a nuvem vê a antena conectada.
    public int? WifiClients { get; set; }
    public DateTimeOffset? WifiAt { get; set; }
    public bool? WifiConnected { get; set; }
}

/// <summary>Tráfego de um link em blocos de 5 minutos (gráfico de 24 h; guardado 90 dias).</summary>
public class LinkTrafficSample : ITenantOwned
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid DeviceId { get; set; }
    /// <summary>Início do bloco de 5 minutos (UTC).</summary>
    public DateTimeOffset BucketStart { get; set; }
    public double InAvg { get; set; }
    public double OutAvg { get; set; }
    public double InMax { get; set; }
    public double OutMax { get; set; }
    public int Samples { get; set; }
}

/// <summary>Versão de firmware recomendada para um modelo (Relatórios → Rede).</summary>
public class FirmwareBaseline : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    /// <summary>Trecho do modelo ou da descrição SNMP (ex.: "C2960X", "UAP-AC-Pro", "RouterOS").</summary>
    public string Match { get; set; } = "";
    public string Recommended { get; set; } = "";
    public string? Notes { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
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

/// <summary>SO e atualizações pendentes de um computador (última coleta; uma linha por máquina).</summary>
public class MachineInventory : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    /// <summary>Equipamento vinculado (pelo IP ou nome). Null = máquina que envia dados mas não está cadastrada.</summary>
    public Guid? DeviceId { get; set; }
    /// <summary>Nome da máquina em maiúsculas, sem o domínio (chave junto com a empresa).</summary>
    public string Hostname { get; set; } = "";
    public string? Domain { get; set; }
    public string[] Ips { get; set; } = [];
    public string? OsLabel { get; set; }
    public string? OsBuild { get; set; }
    public int PendingCount { get; set; }
    public int SecurityCount { get; set; }
    public int AppCount { get; set; }
    public bool AppsAvailable { get; set; }
    public bool RebootPending { get; set; }
    public bool HasErrors { get; set; }
    public string? CollectorVersion { get; set; }
    public DateTimeOffset CollectedAt { get; set; }
    /// <summary>Detalhe completo (JSON do InventoryDetail).</summary>
    public string DataJson { get; set; } = "{}";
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

public enum ChannelType { Email = 0, Teams = 1, Telegram = 2 }

public class NotificationChannel : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public ChannelType Type { get; set; }
    public string Name { get; set; } = "";
    /// <summary>E-mail: destinatários separados por vírgula. Teams: URL do webhook do Workflow. Telegram: chat id.</summary>
    public string Target { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>Níveis que o canal recebe (Critical, High, Warning). Padrão: só Crítico.</summary>
    public string[] Levels { get; set; } = ["Critical"];
    /// <summary>Também avisar quando o problema é resolvido ("voltou").</summary>
    public bool NotifyRecovery { get; set; } = true;
    /// <summary>Segredo criptografado (Telegram: token do bot).</summary>
    public string? SecretProtected { get; set; }
}

/// <summary>Serviço de um servidor (ex.: "SQL Server" na porta 1433).</summary>
public class DeviceService : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid DeviceId { get; set; }
    public string Name { get; set; } = "";
    public int Port { get; set; }
    public int Order { get; set; }
}

public enum SlaIncidentState { Open, Resolved, Canceled, Absorbed }

/// <summary>Configuração de SLA de incidentes. Uma por empresa; criada na primeira consulta (começa a medição).</summary>
public class SlaSettings : ITenantOwned
{
    public Guid TenantId { get; set; }
    public int CriticalMinutes { get; set; } = 240;
    public int HighMinutes { get; set; } = 480;
    public int WarningMinutes { get; set; } = 1440;
    public bool BusinessHoursOnly { get; set; }
    public TimeOnly BusinessStart { get; set; } = new(8, 0);
    public TimeOnly BusinessEnd { get; set; } = new(18, 0);
    /// <summary>Dias úteis como DayOfWeek (0 = domingo). Padrão segunda a sábado.</summary>
    public int[] BusinessDays { get; set; } = [1, 2, 3, 4, 5, 6];
    public string TimeZoneId { get; set; } = "America/Fortaleza";
    public double AvailabilityTargetPercent { get; set; } = 99.5;
    /// <summary>Meta de % de incidentes resolvidos no prazo (velocímetros e e-mail mensal). De 50 a 100.</summary>
    public double OnTimeTargetPercent { get; set; } = 90;
    public bool ReportEnabled { get; set; }
    public string? ReportRecipients { get; set; }
    /// <summary>Último mês cujo relatório foi enviado, "yyyy-MM".</summary>
    public string? LastReportMonth { get; set; }
    public bool ShowOnTv { get; set; }
    /// <summary>Início da medição (criação da configuração).</summary>
    public DateTimeOffset MeasuredSince { get; set; }

    public SlaCalendar ToCalendar() => new(
        TimeZoneId, BusinessHoursOnly, BusinessStart, BusinessEnd,
        BusinessDays.Select(d => (DayOfWeek)d).ToList());
}

/// <summary>Incidente medido pelo SLA (um por queda relevante de equipamento).</summary>
public class SlaIncident : ITenantOwned
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid DeviceId { get; set; }
    public Guid SiteId { get; set; }
    public SlaLevel Level { get; set; }
    public SlaCause Cause { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public int TargetMinutes { get; set; }
    public DateTimeOffset? EscalatedAt { get; set; }
    public int? EscalatedTargetMinutes { get; set; }
    /// <summary>Calendário vigente na abertura (<see cref="SlaCalendar.Serialize"/>).</summary>
    public string Calendar { get; set; } = "";
    public SlaIncidentState State { get; set; }
    /// <summary>Nome do equipamento no momento da abertura (relatórios continuam legíveis se ele for excluído).</summary>
    public string DeviceName { get; set; } = "";
    /// <summary>
    /// Aberto pela regra "equipamento continua fora depois da volta do link". Se voltar em até 2 min, era só o
    /// equipamento se reconectando junto com o link: vira absorvido, não incidente da TI.
    /// </summary>
    public bool OpenedByLinkReturn { get; set; }
    /// <summary>Operadora do link na abertura (congelada; sem FK, o relatório continua se a operadora for excluída).</summary>
    public Guid? LinkProviderId { get; set; }
    /// <summary>Circuito do link na abertura.</summary>
    public string? CircuitId { get; set; }
    /// <summary>Papel do link na abertura (só incidentes de link).</summary>
    public LinkRole? LinkRole { get; set; }

    public SlaFacts ToFacts() => new(
        StartedAt, EndedAt, TargetMinutes, EscalatedAt, EscalatedTargetMinutes, SlaCalendar.Parse(Calendar));
}

/// <summary>Período em que o monitoramento esteve parado (agente offline); não conta como queda do equipamento.</summary>
public class MonitoringGap : ITenantOwned
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
}

/// <summary>Regras do acesso remoto da empresa (Configurações → Acesso remoto).</summary>
public class RemoteSettings : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    /// <summary>Aviso Permitir/Recusar na tela do usuário logado.</summary>
    public bool PromptUser { get; set; } = true;
    /// <summary>Enviar/baixar arquivos durante o acesso.</summary>
    public bool AllowFiles { get; set; }
}

/// <summary>Computador com o agente de acesso remoto (espelho do nó do MeshCentral, atualizado a cada 30 s).</summary>
public class RemoteNode : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    /// <summary>Id do nó no MeshCentral ("node//...").</summary>
    public string MeshNodeId { get; set; } = "";
    public Guid? DeviceId { get; set; }
    public string Hostname { get; set; } = "";
    public string[] Ips { get; set; } = [];
    public bool Online { get; set; }
    public string? LoggedUser { get; set; }
    /// <summary>Último usuário visto logado (fica mesmo depois de sair) e quando foi visto pela última vez.</summary>
    public string? LastLoggedUser { get; set; }
    public DateTimeOffset? LastLoggedAt { get; set; }
    /// <summary>Sessões de tela abertas agora (pelo MeshCentral).</summary>
    public int DesktopSessions { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public enum RemoteSessionResult { Requested, Active, Accepted, Refused, Ended, Failed }

/// <summary>Histórico: cada clique em Conectar.</summary>
public class RemoteSession : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid? DeviceId { get; set; }
    public string DeviceName { get; set; } = "";
    public string? MeshNodeId { get; set; }
    public Guid UserId { get; set; }
    public string UserName { get; set; } = "";
    public string? PcUser { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public RemoteSessionResult Result { get; set; } = RemoteSessionResult.Requested;
}

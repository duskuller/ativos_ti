// Tipos espelhando docs/api-contract.md. Manter em sincronia com o contrato.

export type DeviceStatus = 'Unknown' | 'Up' | 'Degraded' | 'Down' | 'Unreachable';
export type SiteStatus = 'Unknown' | 'Ok' | 'Warning' | 'LinkDown';
export type DeviceCategory =
  | 'Link' | 'Firewall' | 'Switch' | 'Printer' | 'IpPhone'
  | 'AccessPoint' | 'Camera' | 'Server' | 'Other'
  | 'Desktop' | 'Scale' | 'BarcodeReader' | 'Tv'
  | 'Ups' | 'FiscalSat' | 'Pos' | 'Recorder' | 'TimeClock' | 'AccessControl' | 'TemperatureSensor' | 'Radio' | 'Pbx' | 'Storage' | 'Notebook';
export type CheckMethod = 'Auto' | 'Icmp' | 'Tcp';
export type ChannelType = 'Email' | 'Teams' | 'Telegram';
export type AlertLevel = 'Critical' | 'High' | 'Warning';
export type UserRole = 'Admin' | 'Viewer';

// ---- Autenticação ----
export interface Me { name: string; email: string; role: UserRole; tenantName: string; mustChangePassword?: boolean; source?: 'Local' | 'Directory';
  /** Tipos renomeados pela empresa (nome do enum → nome novo). */
  categoryLabels?: Partial<Record<DeviceCategory, string>>;
  /** Versão do servidor (ex.: "1.1.4"), mostrada no menu. */
  version?: string | null }

// ---- Painel ----
export interface DashboardSnapshot {
  tenantName: string;
  generatedAt: string;
  agent: { anyAgent: boolean; online: boolean; lastSeen: string | null };
  totals: { devices: number; up: number; problems: number; unreachable: number; sitesLinkDown: number };
  sites: SiteView[];
  categories: CategoryView[];
  recentEvents: EventView[];
  /** Grupos MONITORADOS, na ordem de exibição (tipos padrão, depois os da empresa). */
  groups: GroupDef[];
  /** Servidores em destaque (tipo Servidores ou com serviços), problemas primeiro. */
  servers?: ServerView[];
  /** Quadro "SLA · prazos" (incidentes abertos, vencimento mais próximo primeiro); null = quadro desligado. */
  sla?: SlaIncidentRow[] | null;
  /** Totais de TODOS os incidentes abertos (a lista `sla` mostra no máximo 5). Ausentes em servidores antigos. */
  slaOpenTotal?: number | null;
  slaOpenLate?: number | null;
  /** Alguma planta tem antena posicionada: mostra a visão "Wi-Fi" (mapa de calor). */
  hasWifiMap?: boolean;
}

export interface ServiceStatus { name: string; port: number; up: boolean; latencyMs: number | null }
export interface DiskUsage { name: string; percent: number; totalGb: number | null }
export interface ResourceUsage { cpuPercent: number | null; memoryPercent: number | null; disks: DiskUsage[] | null; at: string }
export interface ResourceLimits { cpuPercent: number; memoryPercent: number; diskPercent: number }
export interface ServerView {
  deviceId: string; name: string; ip: string; siteId: string; siteName: string;
  status: DeviceStatus; reason: string | null; since: string; isCritical: boolean;
  services: ServiceStatus[]; configuredServices: string[];
  resources: ResourceUsage | null;
  /** null = não monitora recursos. */
  limits: ResourceLimits | null;
}
export interface ServerServiceDef { name: string; port: number }
export interface ServerConfig {
  id: string; name: string; snmpEnabled: boolean; monitorResources: boolean;
  cpuLimit: number; memoryLimit: number; diskLimit: number;
  services: ServerServiceDef[]; common: ServerServiceDef[];
}
export interface ServerConfigInput { services: ServerServiceDef[]; monitorResources: boolean; cpuLimit: number; memoryLimit: number; diskLimit: number }

/** Um grupo do painel: tipo padrão (key = "Printer") ou grupo da empresa (key = "g:<guid>"). */
export interface GroupDef { key: string; label: string; icon: string; custom: boolean }

/** Subcategoria da filial (só as que ela tem), na ordem de GroupDef. */
export interface SiteGroupView {
  key: string; total: number; up: number; problems: number; unreachable: number;
  /** Pior estado do grupo. */
  status: DeviceStatus;
}

/** Equipamento da filial com problema (Down/Degraded); porta de entrada primeiro. */
export interface SiteItemView {
  deviceId: string; name: string; sector: string | null; ip: string; groupKey: string;
  status: DeviceStatus; reason: string | null; since: string; isCritical: boolean; isGateway: boolean;
  /** Em manutenção programada (dele ou da filial) até esta hora; sem aviso e sem SLA. */
  maintenanceUntil?: string | null;
}

export interface SiteView {
  id: string; name: string; city: string | null; state: string | null;
  lat: number | null; lon: number | null; isHq: boolean;
  status: SiteStatus; linkStatus: DeviceStatus | null;
  linkLatencyMs: number | null; linkLossPercent: number | null; linkDownSince: string | null;
  total: number; up: number; problems: number; unreachable: number;
  groups: SiteGroupView[];
  items: SiteItemView[];
  /** Links monitorados da filial (principal primeiro, depois nome). Ausente em servidores antigos. */
  links?: SiteLinkView[];
  /** "Funcionando no backup (Claro)" quando um link está fora e outro no ar; senão null. */
  backupNote?: string | null;
  /** Filial inteira em manutenção programada até esta hora (sem avisos e sem SLA). */
  maintenanceUntil?: string | null;
  /** Wi-Fi (ExtremeCloud IQ): aparelhos conectados agora e antenas cheias. null = sem leitura. */
  wifi?: SiteWifiView | null;
}

export interface SiteWifiView { clients: number; aps: number; fullAps: string[] }

export type LinkRole = 'Primary' | 'Backup';
export interface SiteLinkView {
  deviceId: string; name: string; provider: string | null; role: LinkRole; status: DeviceStatus;
  /** Velocidade contratada e tráfego agora (só com medição recente; servidores antigos não enviam). */
  bandwidthMbps?: number | null; inMbps?: number | null; outMbps?: number | null;
  inPercent?: number | null; outPercent?: number | null;
  /** Aviso "link quase cheio" ativo. */
  trafficFull?: boolean;
}

export interface CategoryView {
  category: DeviceCategory; key: string; label: string; icon: string;
  total: number; up: number; problems: number; unreachable: number;
  items: ProblemView[];
}

export interface ProblemView {
  deviceId: string; siteId: string; siteName: string; sector: string | null;
  deviceName: string; ip: string; status: DeviceStatus; reason: string | null;
  since: string; isCritical: boolean;
  maintenanceUntil?: string | null;
}

export interface EventView {
  at: string; siteName: string; deviceName: string; status: DeviceStatus;
  reason: string | null; ended: boolean; endedAt: string | null;
}

// ---- Filiais (unidades) ----
export interface SiteDto {
  id: string; name: string; city: string | null; state: string | null; address: string | null;
  latitude: number | null; longitude: number | null; isHeadquarters: boolean;
  /** Compatibilidade: primeiro link Principal da filial (os links são marcados no equipamento). */
  gatewayDeviceId: string | null; deviceCount: number;
  /** Compatibilidade: operadora do link principal. */
  linkProvider: string | null;
}
export interface SiteInput {
  name: string; city?: string | null; state?: string | null; address?: string | null;
  latitude?: number | null; longitude?: number | null; isHeadquarters: boolean;
}

// ---- Equipamentos ----
export interface DeviceDetails {
  printerAlerts?: string[];
  supplies?: { name: string; percent: number | null }[];
  portDiagnosis?: string;
  services?: ServiceStatus[] | null;
  resources?: ResourceUsage | null;
  /** Nobreak (UPS-MIB). */
  power?: PowerStatus | null;
  /** Sensor de temperatura. */
  temperatureC?: number | null;
  /** Tráfego do link na última medição (agente 1.1.18+). */
  traffic?: LinkTraffic | null;
}
export interface LinkTraffic { inMbps: number; outMbps: number; speedMbps: number | null; interface: string | null; at: string }
/** Porta lida por SNMP (para escolher a porta do link). */
export interface NetInterface { index: number; name: string; alias: string | null; speedMbps: number | null; up: boolean | null }
export interface InterfacesDto { readAt: string | null; interfaces: NetInterface[] }
export interface TrafficPoint { at: string; inMbps: number; outMbps: number; inMaxMbps: number; outMaxMbps: number }
export interface TrafficDto {
  deviceId: string; name: string; bandwidthMbps: number | null; inMbps: number | null; outMbps: number | null;
  at: string | null; full: boolean; points: TrafficPoint[];
  /** O link tem porta de tráfego cadastrada. */
  configured: boolean;
}
export interface PowerStatus { onBattery: boolean; batteryStatus: string; chargePercent: number | null; minutesRemaining: number | null; secondsOnBattery: number | null }
export interface SensorConfig {
  id: string; name: string; category: DeviceCategory; snmpEnabled: boolean;
  upsWarnBelowPercent: number; oid: string | null; divisor: number; warnAbove: number; criticalAbove: number;
}
export interface SensorConfigInput { upsWarnBelowPercent: number; oid?: string | null; divisor: number; warnAbove: number; criticalAbove: number }
export interface DeviceDto {
  id: string; siteId: string; siteName: string; name: string; sector: string | null; ip: string;
  category: DeviceCategory; method: CheckMethod; tcpPort: number | null; isCritical: boolean; enabled: boolean;
  snmpEnabled: boolean; snmpCommunity: string | null; snmpVersion: number;
  uplinkSwitchId: string | null; uplinkPort: string | null; isGateway: boolean;
  status: DeviceStatus; reason: string | null; since: string | null;
  latencyMs: number | null; lossPercent: number | null; details: DeviceDetails | null;
  groupId: string | null;
  /** Pode ficar desligado (notebook): "Fora" aparece como "Desligado", sem aviso e sem SLA. */
  mayBeOff?: boolean;
  /** false = tipo/grupo desligado em "O que monitorar" ou equipamento inativo. */
  monitored: boolean;
  /** Só links (isGateway = "é link da filial"): operadora, papel, circuito e velocidade. */
  linkProviderId?: string | null; linkRole?: LinkRole; circuitId?: string | null; bandwidthMbps?: number | null;
  /** SO e atualizações pendentes (coletor no PC). */
  inventory?: InventorySummary | null;
  remote?: RemoteSummary | null;
  serialNumber?: string | null;
  /** Garantia até (aaaa-mm-dd). */
  warrantyUntil?: string | null;
  /** Links: equipamento onde ler o tráfego (null = o próprio link) e a porta ligada à operadora. */
  trafficDeviceId?: string | null; trafficInterface?: string | null;
}
export interface DeviceInput {
  siteId: string; name: string; sector?: string | null; ip: string; category: DeviceCategory;
  method: CheckMethod; tcpPort?: number | null; isCritical: boolean; enabled: boolean;
  snmpEnabled: boolean; snmpCommunity?: string | null; snmpVersion: number;
  /** isGateway = "Link da filial (porta de entrada)"; os campos de link são apagados quando false. */
  uplinkSwitchId?: string | null; uplinkPort?: string | null; isGateway: boolean;
  groupId?: string | null;
  linkProviderId?: string | null; linkRole?: LinkRole; circuitId?: string | null; bandwidthMbps?: number | null;
  /** Pode ficar desligado (notebook). Ausente = notebook novo já vem marcado. */
  mayBeOff?: boolean;
  /** Ausente = mantém; '' = limpa. */
  serialNumber?: string;
  /** aaaa-mm-dd; ausente = mantém; '' = limpa. */
  warrantyUntil?: string;
  /** Velocidade do link: porta ('' = não mede; ausente = mantém) e equipamento (null = o próprio link). */
  trafficDeviceId?: string | null; trafficInterface?: string;
}

// ---- Janela de manutenção, garantias e licenças ----
export type MaintenanceState = 'Active' | 'Scheduled' | 'Ended';
export interface MaintenanceDto {
  id: string; siteId: string | null; deviceId: string | null; target: string; siteName: string | null;
  startsAt: string; endsAt: string; reason: string; createdBy: string | null; createdAt: string; state: MaintenanceState;
}
export interface MaintenanceInput { siteId: string | null; deviceId: string | null; startsAt: string; endsAt: string; reason: string }
export interface WarrantyDto {
  deviceId: string; name: string; ip: string; siteId: string; siteName: string; category: DeviceCategory;
  serialNumber: string | null; warrantyUntil: string; daysLeft: number;
}
export interface LicenseDto { id: string; name: string; vendor: string | null; quantity: number | null; expiresAt: string; notes: string | null; daysLeft: number }
export interface LicenseInput { name: string; vendor: string | null; quantity: number | null; expiresAt: string; notes: string | null }

// ---- Coletor de SO e atualizações (script em cada PC) ----
/** Resumo para a lista de Equipamentos. Ausente = a máquina não tem o coletor. */
export interface InventorySummary {
  os: string | null; osBuild: string | null;
  /** Atualizações (sem definições do antivírus) + programas. */
  pending: number; security: number; apps: number; rebootPending: boolean;
  collectedAt: string; stale: boolean; hasErrors: boolean;
  /** false = winget indisponível na máquina (programas não verificados). */
  appsAvailable: boolean;
}
export type UpdateKind = 'Security' | 'Critical' | 'Office' | 'Driver' | 'Feature' | 'Definition' | 'Other';
export interface PendingUpdate {
  title: string; kb: string | null; kind: UpdateKind; isSecurity: boolean; severity: string | null;
  sizeMb: number | null; releasedAt: string | null; categories: string | null;
}
export interface AppUpdate { name: string; id: string | null; currentVersion: string | null; availableVersion: string | null }
export interface OsInfo { caption: string | null; version: string | null; build: string | null; displayVersion: string | null; architecture: string | null; lastBootAt: string | null }
export interface InventoryView {
  id: string; deviceId: string | null; deviceName: string | null; siteName: string | null; hostname: string; domain: string | null;
  ips: string[]; summary: InventorySummary; collectorVersion: string | null;
  detail: { os: OsInfo | null; updates: PendingUpdate[]; apps: AppUpdate[] | null; officeVersion: string | null; officeChannel: string | null; lastUpdateInstalledAt: string | null; errors: string[] | null;
    disks?: DiskInfo[] | null; security?: SecurityInfo | null; hardware?: HardwareInfo | null };
}
export interface UnlinkedMachine { id: string; hostname: string; domain: string | null; ips: string[]; os: string | null; pending: number; collectedAt: string }
export interface CollectorStatus { configured: boolean; keyPrefix: string | null; keyCreatedAt: string | null; serverUrl: string; machines: number; last24h: number; unlinked: number }

/** Configurações → Computadores (GPO): chave única do coletor + acesso remoto. */
export interface PcStatus {
  configured: boolean; keyPrefix: string | null; keyCreatedAt: string | null; serverUrl: string; oldKeys: boolean;
  computers: number; collecting: number; collectorUnlinked: number; remoteEnabled: boolean; remoteInstalled: number; remoteOnline: number;
}

// ---- Operadoras ----
export interface ProviderDto {
  id: string; name: string; supportPhone: string | null; supportEmail: string | null; contractNumber: string | null;
  /** Prazo de reparo do contrato em horas (0,25–720); null = usa o prazo do SLA. */
  contractRepairHours: number | null; notes: string | null; linkCount: number;
}
export interface ProviderInput {
  name: string; supportPhone?: string | null; supportEmail?: string | null; contractNumber?: string | null;
  contractRepairHours?: number | null; notes?: string | null;
}

// ---- O que monitorar ----
export interface CategoryToggle { category: DeviceCategory; label: string; defaultLabel?: string; icon: string; monitored: boolean; deviceCount: number }
export interface CustomGroup { id: string; name: string; icon: string; monitored: boolean; deviceCount: number }
export interface GroupsResponse { categories: CategoryToggle[]; custom: CustomGroup[]; icons: string[] }
export interface GroupInput { name: string; icon: string; monitored: boolean }

// ---- Avisos ----
export interface ChannelDto {
  id: string; type: ChannelType; name: string; target: string; enabled: boolean;
  levels: AlertLevel[]; notifyRecovery: boolean; hasSecret: boolean;
}
export interface ChannelInput {
  type: ChannelType; name: string; target: string; enabled: boolean; levels: AlertLevel[]; notifyRecovery: boolean;
  /** Telegram: token do bot (só escrita; vazio mantém o atual). */
  secret?: string | null;
}

// ---- Servidor de e-mail ----
/** Criptografia do SMTP: STARTTLS (587), TLS direto (465) ou sem criptografia (só se escolhido). */
export type SmtpSecurity = 'StartTls' | 'SslOnConnect' | 'None';
export interface EmailSettings { host: string | null; port: number; user: string | null; from: string | null; security: SmtpSecurity; insecure: boolean; hasPassword: boolean; usingServerDefault: boolean }
export interface EmailSettingsInput { host: string; port: number; user: string; password?: string | null; from: string; security: SmtpSecurity }
export interface ChannelTestResult { ok: boolean; error: string | null }

// ---- Agentes ----
export interface AgentDto {
  id: string; name: string; keyPrefix: string; lastSeen: string | null; version: string | null; online: boolean;
  /** Versão mais antiga que a do servidor: atualizar o agente. */
  outdated?: boolean; latestVersion?: string;
}
export interface AgentCreated { id: string; name: string; key: string }

// ---- Geolocalização ----
export interface GeocodeResult { label: string; lat: number; lon: number; city?: string | null; state?: string | null;
  /** true = ponto no centro da cidade (rua não achada ou OpenStreetMap fora do alcance do servidor). */
  approximate?: boolean }
/** Endereço de um CEP (ViaCEP). */
export interface CepInfo { cep: string; street: string | null; district: string | null; city: string; state: string; ibge?: string | null }

// ---- Zabbix ----
export interface ZabbixGroup {
  groupId: string; name: string; hostCount: number; existingSiteId: string | null;
  lat: number | null; lon: number | null;
}
export interface ZabbixHost {
  hostId: string; name: string; ip: string; groupIds: string[]; suggestedCategory: DeviceCategory;
  snmpEnabled: boolean; snmpCommunity: string | null; alreadyImported: boolean;
}
export interface ZabbixPreview { version: string; groups: ZabbixGroup[]; hosts: ZabbixHost[] }
export interface ZabbixImportRequest {
  sites: { groupId: string; name: string; latitude?: number | null; longitude?: number | null }[];
  devices: {
    hostId: string; groupId: string; name: string; ip: string; category: DeviceCategory;
    sector?: string | null; snmpEnabled: boolean; snmpCommunity?: string | null;
  }[];
}
export interface ZabbixImportResult { sitesCreated: number; devicesCreated: number }

// ---- Importar planilha (Equipamentos) ----
export type ImportRowStatus = 'New' | 'NewSite' | 'Duplicate' | 'Error';
export interface ImportPreviewRow {
  line: number; site: string; name: string; ip: string; category: DeviceCategory | null; sector: string | null;
  critical: boolean; snmp: boolean; monitorResources: boolean; status: ImportRowStatus; message: string | null;
}
export interface ImportPreview { rows: ImportPreviewRow[]; toCreate: number; newSites: number; duplicates: number; errors: number }
export interface ImportResult { devicesCreated: number; sitesCreated: number; skipped: number }

// ---- Histórico ----
export interface OutageItem {
  id: string; siteName: string; deviceName: string; ip: string; category: DeviceCategory;
  status: DeviceStatus; reason: string | null; startedAt: string; endedAt: string | null; durationSeconds: number;
}
export interface OutagesResponse {
  items: OutageItem[];
  availability: { siteId: string; siteName: string; percent: number }[];
}

// ---- Configurações ----
export interface Settings { tenantName: string; tvUrl: string }

// ---- Logotipo / marca ----
export interface Branding { name: string | null; logoVersion: number | null;
  /** true na instalação do IIS: esconde o link "código-fonte". */
  hideSourceLink?: boolean }

// ---- Usuários ----
export type UserSource = 'Local' | 'Directory';
export interface UserDto {
  id: string; name: string; email: string; role: UserRole; source: UserSource; username: string | null;
  active: boolean; lastLoginAt: string | null; mustChangePassword: boolean; isMe: boolean;
}
export interface UserCreate { name: string; email: string; role: UserRole; password: string }
export interface UserUpdate { name: string; role: UserRole; active: boolean }

// ---- Active Directory ----
export interface DirectorySettings {
  enabled: boolean; host: string; port: number; useSsl: boolean; domain: string;
  netbiosName: string | null; baseDn: string | null; adminGroup: string | null; viewerGroup: string | null;
}
export interface DirectorySettingsView extends DirectorySettings { effectiveBaseDn: string | null; /** true = sem LDAPS (senha sem criptografia) */ insecure?: boolean }
export interface DirectoryTestResult { ok: boolean; message: string; groups?: string[] | null }

// ---- Varredura de rede ----
export type ScanStatus = 'Pending' | 'Running' | 'Done' | 'Failed';
export interface ScanHost {
  ip: string; hostname: string | null; latencyMs: number | null; openPorts: number[];
  snmpSysName: string | null; snmpSysDescr: string | null;
  suggestedCategory: DeviceCategory; suggestedName: string; existingName: string | null;
}
export interface ScanView {
  id: string; siteId: string; target: string; status: ScanStatus; scanned: number; total: number; error: string | null;
  createdAt: string; startedAt: string | null; finishedAt: string | null; hosts: ScanHost[];
  /** Portas que responderam em quase todos os IPs (firewall/SIP ALG): ignoradas na sugestão do tipo. */
  interceptedPorts?: number[];
  /** IPs escondidos: não responderam ao ping e só apareceram pela porta do firewall (agentes 1.1.4+). */
  hiddenPhantoms?: number;
}
export interface BulkDevice { ip: string; name: string; category: DeviceCategory; groupId?: string | null; sector?: string | null }
export interface BulkResult { created: number; skipped: number }

// ---- SLA de incidentes ----
export type SlaLevel = 'Critical' | 'High' | 'Warning';
export type SlaCause = 'Ti' | 'Operadora';
export type SlaOutcome = 'OpenOnTime' | 'OpenLate' | 'OnTime' | 'Late';
export interface SlaTotals {
  onTimePercent: number | null; tiPercent: number | null; operadoraPercent: number | null;
  onTime: number; late: number; openCount: number; openLate: number;
  avgResolutionMinutes: number | null; availabilityPercent: number | null;
}
export interface SlaIncidentRow {
  id: number; siteName: string; deviceName: string; level: SlaLevel; cause: SlaCause;
  startedAt: string; endedAt: string | null; outcome: SlaOutcome;
  /** Minutos contados no prazo (respeita horário comercial e pausas). */
  countedMinutes: number;
  /** Abertos no prazo: minutos de prazo que faltam. */
  remainingMinutes: number | null;
  dueAt: string | null;
  /** Fora do prazo: minutos de relógio além do vencimento. */
  lateMinutes?: number | null;
  /** Só abertos: prazo efetivo em minutos contados (início → vencimento) = uma volta do relógio do prazo. */
  targetMinutes?: number | null;
  /** Quedas de link: operadora congelada no incidente, circuito e papel do link. */
  provider?: string | null; circuitId?: string | null; linkRole?: LinkRole | null;
}
export interface SlaSiteRow {
  siteId: string; siteName: string; provider: string | null; availabilityPercent: number | null;
  targetPercent: number; downMinutes: number; allowedMinutes: number;
}
export interface SlaProviderRow {
  provider: string; sites: number; availabilityPercent: number | null; outages: number; avgRepairMinutes: number | null; late: number;
  /** null = operadora antiga só com nome (sem cadastro). */
  providerId?: string | null; links?: number;
  supportPhone?: string | null; supportEmail?: string | null; contractNumber?: string | null; contractRepairHours?: number | null;
}
export interface SlaLevelRow { level: SlaLevel; targetMinutes: number; onTime: number; late: number }
export interface SlaMonthRow { month: string; onTimePercent: number | null }
export interface SlaTargets {
  criticalMinutes: number; highMinutes: number; warningMinutes: number; businessHoursOnly: boolean;
  businessStart: string; businessEnd: string; businessDays: number[]; timeZoneId: string; availabilityTargetPercent: number;
  /** Meta de % no prazo (padrão 90). Ausente em servidores antigos. */
  onTimeTargetPercent?: number;
}
export interface SlaReport {
  tenantName: string; from: string; to: string; measuredSince: string; totals: SlaTotals;
  byLevel: SlaLevelRow[]; open: SlaIncidentRow[]; incidents: SlaIncidentRow[];
  sites: SlaSiteRow[]; providers: SlaProviderRow[]; months: SlaMonthRow[];
  unmonitoredHours: number; targets: SlaTargets;
}
/** Configurações de SLA (minutos; dias = 0 domingo … 6 sábado). measuredSince é só leitura. */
export interface SlaSettings {
  criticalMinutes: number; highMinutes: number; warningMinutes: number; businessHoursOnly: boolean;
  businessStart: string; businessEnd: string; businessDays: number[]; timeZoneId: string;
  availabilityTargetPercent: number; reportEnabled: boolean; reportRecipients: string | null; showOnTv: boolean;
  measuredSince?: string | null;
  /** Meta de % no prazo, 50–100 (padrão 90). */
  onTimeTargetPercent?: number | null;
}

// ---------- Acesso remoto ----------
export interface RemoteSummary { online: boolean; loggedUser: string | null; lastSeenAt: string | null; inUseBy: string | null }
export interface RemoteSettings { promptUser: boolean; allowFiles: boolean }
export interface RemoteStatus {
  enabled: boolean; problem: string | null; configured: boolean; keyPrefix: string | null; keyCreatedAt: string | null;
  serverUrl: string; meshUrl: string | null; installed: number; online: number; computers: number; unlinked: number;
  settings: RemoteSettings | null;
}
export type RemoteSessionResult = 'Requested' | 'Active' | 'Accepted' | 'Refused' | 'Ended' | 'Failed';
export interface RemoteSessionView {
  id: string; startedAt: string; endedAt: string | null; userName: string; deviceName: string; deviceId: string | null;
  pcUser: string | null; result: RemoteSessionResult;
}
export interface RemoteNodeView { id: string; hostname: string; ips: string[]; online: boolean; loggedUser: string | null; lastSeenAt: string | null }

// ---------------- Relatórios (menu Relatórios, admin) ----------------

export interface ComputerReportRow {
  deviceId: string | null; name: string; siteName: string | null; sector: string | null; ip: string | null;
  category: DeviceCategory | null; registered: boolean; status: DeviceStatus | null; mayBeOff: boolean;
  osLabel: string | null; osBuild: string | null; osUnsupported: boolean; lastBootAt: string | null; daysSinceBoot: number | null;
  pending: number | null; security: number | null; rebootPending: boolean | null; lastUpdateInstalledAt: string | null;
  lastLogonUser: string | null; lastLogonAt: string | null; currentUser: string | null; lastOnlineAt: string | null;
  daysOffline: number | null; collectedAt: string | null; collectorStale: boolean; remoteInstalled: boolean; remoteOnline: boolean;
  disks: DiskInfo[] | null; fullestDrive: string | null; fullestUsedPercent: number | null; fullestFreeGb: number | null;
  disksFull: number; antivirusName: string | null; protectionIssues: string[] | null; bitLockerOn: boolean | null;
  firewallEnabled: boolean | null; hardware: HardwareInfo | null;
}

export interface DiskInfo { drive: string; label: string | null; sizeGb: number | null; freeGb: number | null }
export interface SecurityInfo {
  antivirusName: string | null; antivirusEnabled: boolean | null; realTimeProtection: boolean | null;
  signaturesUpToDate: boolean | null; signaturesUpdatedAt: string | null; firewallEnabled: boolean | null;
  firewallOffProfiles: string[] | null; bitLockerOn: boolean | null; bitLockerStatus: string | null;
}
export interface HardwareInfo {
  manufacturer: string | null; model: string | null; serialNumber: string | null; memoryGb: number | null;
  cpu: string | null; osInstalledAt: string | null; biosVersion: string | null;
}

export interface DeviceReportRow {
  id: string; name: string; siteName: string; sector: string | null; ip: string; category: DeviceCategory; isCritical: boolean;
  enabled: boolean; mayBeOff: boolean; isLink: boolean; status: DeviceStatus; since: string | null; lastOnlineAt: string | null;
  availabilityPercent: number | null; outages: number; downMinutes: number; longestMinutes: number;
}

export interface LinkReportRow {
  id: string; name: string; siteName: string; provider: string | null; role: LinkRole; circuitId: string | null;
  bandwidthMbps: number | null; ip: string; enabled: boolean; status: DeviceStatus; since: string | null;
  availabilityPercent: number | null; outages: number; downMinutes: number; longestMinutes: number; avgRepairMinutes: number | null;
}

export interface OutageReportRow {
  id: number; deviceId: string; deviceName: string; siteName: string; category: DeviceCategory; isLink: boolean; mayBeOff: boolean;
  status: DeviceStatus; reason: string | null; startedAt: string; endedAt: string | null; durationMinutes: number;
}

export type FirmwareCheck = 'NoBaseline' | 'Unknown' | 'UpToDate' | 'Outdated' | 'Newer';
export interface NetworkReportRow {
  id: string; name: string; siteName: string; sector: string | null; ip: string; category: DeviceCategory; enabled: boolean;
  status: DeviceStatus; snmpEnabled: boolean; description: string | null; model: string | null; firmware: string | null;
  bootAt: string | null; daysSinceBoot: number | null; sysInfoAt: string | null; noSnmpData: boolean;
  recommended: string | null; baselineMatch: string | null; firmwareCheck: FirmwareCheck;
}
export interface FirmwareBaseline { id: string; match: string; recommended: string; notes: string | null; updatedAt: string }
export interface FirmwareInput { match: string; recommended: string; notes?: string | null }
export interface PeriodReport<T> { from: string; to: string; unmonitoredHours: number; rows: T[]; truncated: boolean }

// ---------- Antenas (ExtremeCloud IQ) e mapa de calor ----------
export type WifiLevel = 'Normal' | 'Busy' | 'Full';
export interface XiqAp { id: string; name: string; ip: string | null; serial: string | null; mac: string | null; connected: boolean | null; clients: number | null; model: string | null }
export interface WifiSettings {
  enabled: boolean; apiUrl: string; hasToken: boolean; lastSyncAt: string | null; lastOkAt: string | null; lastError: string | null;
  apsFound: number; apsMatched: number; unmatched: XiqAp[];
}
export interface WifiSettingsInput { enabled: boolean; apiUrl?: string | null; token?: string | null }
export interface WifiSyncResult { ok: boolean; error: string | null; found: number; matched: number; clients: number; settings: WifiSettings | null }
export interface FloorPlan { id: string; siteId: string; name: string; sortOrder: number; width: number; height: number; updatedAt: string }
export interface WifiAp {
  deviceId: string; name: string; ip: string; status: DeviceStatus; floorPlanId: string | null; x: number | null; y: number | null;
  clients: number | null; connected: boolean | null; at: string | null; warnAbove: number; fullAbove: number; customLimits: boolean; level: WifiLevel | null;
}
export interface SiteWifi { siteId: string; siteName: string; plans: FloorPlan[]; aps: WifiAp[]; clients: number; integration: boolean }
export interface WifiHistory { hours: string[]; aps: Record<string, (number | null)[]> }
export interface WifiPeakHours {
  average: (number | null)[][]; max: number[][]; peakWeekday: number | null; peakHour: number | null; peakAverage: number | null;
  hourAverage: (number | null)[]; samples: number;
}
export interface WifiApReportRow {
  deviceId: string; name: string; siteName: string; planName: string | null; average: number | null; max: number | null;
  peakWeekday: number | null; peakHour: number | null; peakAverage: number | null;
}
export interface WifiReport { peak: WifiPeakHours; aps: WifiApReportRow[]; timeZoneId: string; days: number }

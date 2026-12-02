// Tipos espelhando docs/api-contract.md. Manter em sincronia com o contrato.

export type DeviceStatus = 'Unknown' | 'Up' | 'Degraded' | 'Down' | 'Unreachable';
export type SiteStatus = 'Unknown' | 'Ok' | 'Warning' | 'LinkDown';
export type DeviceCategory =
  | 'Link' | 'Firewall' | 'Switch' | 'Printer' | 'IpPhone'
  | 'AccessPoint' | 'Camera' | 'Server' | 'Other';
export type CheckMethod = 'Auto' | 'Icmp' | 'Tcp';
export type ChannelType = 'Email' | 'Teams';
export type UserRole = 'Admin' | 'Viewer';

// ---- Autenticação ----
export interface Me { name: string; email: string; role: UserRole; tenantName: string; mustChangePassword?: boolean }

// ---- Painel ----
export interface DashboardSnapshot {
  tenantName: string;
  generatedAt: string;
  agent: { anyAgent: boolean; online: boolean; lastSeen: string | null };
  totals: { devices: number; up: number; problems: number; unreachable: number; sitesLinkDown: number };
  sites: SiteView[];
  categories: CategoryView[];
  recentEvents: EventView[];
}

export interface SiteView {
  id: string; name: string; city: string | null; state: string | null;
  lat: number | null; lon: number | null; isHq: boolean;
  status: SiteStatus; linkStatus: DeviceStatus | null;
  linkLatencyMs: number | null; linkLossPercent: number | null; linkDownSince: string | null;
  total: number; up: number; problems: number; unreachable: number;
}

export interface CategoryView {
  category: DeviceCategory; label: string;
  total: number; up: number; problems: number; unreachable: number;
  items: ProblemView[];
}

export interface ProblemView {
  deviceId: string; siteId: string; siteName: string; sector: string | null;
  deviceName: string; ip: string; status: DeviceStatus; reason: string | null;
  since: string; isCritical: boolean;
}

export interface EventView {
  at: string; siteName: string; deviceName: string; status: DeviceStatus;
  reason: string | null; ended: boolean; endedAt: string | null;
}

// ---- Unidades ----
export interface SiteDto {
  id: string; name: string; city: string | null; state: string | null; address: string | null;
  latitude: number | null; longitude: number | null; isHeadquarters: boolean;
  gatewayDeviceId: string | null; deviceCount: number;
}
export interface SiteInput {
  name: string; city?: string | null; state?: string | null; address?: string | null;
  latitude?: number | null; longitude?: number | null; isHeadquarters: boolean;
  gatewayDeviceId?: string | null;
}

// ---- Equipamentos ----
export interface DeviceDetails {
  printerAlerts?: string[];
  supplies?: { name: string; percent: number | null }[];
  portDiagnosis?: string;
}
export interface DeviceDto {
  id: string; siteId: string; siteName: string; name: string; sector: string | null; ip: string;
  category: DeviceCategory; method: CheckMethod; tcpPort: number | null; isCritical: boolean; enabled: boolean;
  snmpEnabled: boolean; snmpCommunity: string | null; snmpVersion: number;
  uplinkSwitchId: string | null; uplinkPort: string | null; isGateway: boolean;
  status: DeviceStatus; reason: string | null; since: string | null;
  latencyMs: number | null; lossPercent: number | null; details: DeviceDetails | null;
}
export interface DeviceInput {
  siteId: string; name: string; sector?: string | null; ip: string; category: DeviceCategory;
  method: CheckMethod; tcpPort?: number | null; isCritical: boolean; enabled: boolean;
  snmpEnabled: boolean; snmpCommunity?: string | null; snmpVersion: number;
  uplinkSwitchId?: string | null; uplinkPort?: string | null; isGateway: boolean;
}

// ---- Avisos ----
export interface ChannelDto { id: string; type: ChannelType; name: string; target: string; enabled: boolean }
export type ChannelInput = Omit<ChannelDto, 'id'>;
export interface ChannelTestResult { ok: boolean; error: string | null }

// ---- Agentes ----
export interface AgentDto {
  id: string; name: string; keyPrefix: string; lastSeen: string | null; version: string | null; online: boolean;
}
export interface AgentCreated { id: string; name: string; key: string }

// ---- Geolocalização ----
export interface GeocodeResult { label: string; lat: number; lon: number }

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

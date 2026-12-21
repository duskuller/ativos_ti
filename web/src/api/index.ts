// Endpoints da API (ver docs/api-contract.md).
import { request } from './client';
import type {
  SensorConfig, SensorConfigInput,
  ServerConfig, ServerConfigInput,
  EmailSettings, EmailSettingsInput,
  Branding, BulkDevice, BulkResult, DirectorySettings, DirectorySettingsView, DirectoryTestResult, ScanView,
  UserCreate, UserDto, UserUpdate,
  AgentCreated, AgentDto, ChannelDto, ChannelInput, ChannelTestResult, DashboardSnapshot, DeviceDto,
  DeviceInput, GeocodeResult, CepInfo, SlaReport, SlaSettings, GroupInput, GroupsResponse, CustomGroup, DeviceCategory, Me, OutagesResponse, ProviderDto, ProviderInput, Settings, SiteDto, SiteInput, ZabbixImportRequest,
  MaintenanceDto, MaintenanceInput, WarrantyDto, LicenseDto, LicenseInput, TrafficDto, InterfacesDto,
  WifiSettings, WifiSettingsInput, WifiSyncResult, FloorPlan, SiteWifi, WifiHistory, WifiReport,
  ZabbixImportResult, ZabbixPreview, ImportPreview, ImportResult, InventoryView, UnlinkedMachine, CollectorStatus, PcStatus, RemoteStatus, ComputerReportRow, DeviceReportRow, LinkReportRow, OutageReportRow, PeriodReport, NetworkReportRow, FirmwareBaseline, FirmwareInput, RemoteSettings, RemoteSessionView, RemoteNodeView,
} from './types';

export * from './types';
export { ApiError, errorMessage, setUnauthorizedHandler } from './client';

export const api = {
  auth: {
    login: (email: string, password: string) =>
      request<Me>('/api/auth/login', { method: 'POST', body: { email, password }, silent401: true }),
    logout: () => request<void>('/api/auth/logout', { method: 'POST', silent401: true }),
    me: () => request<Me>('/api/auth/me', { silent401: true }),
    changePassword: (currentPassword: string, newPassword: string) =>
      request<void>('/api/auth/password', { method: 'POST', body: { currentPassword, newPassword } }),
  },

  dashboard: () => request<DashboardSnapshot>('/api/dashboard', { silent401: true }),

  sites: {
    list: () => request<SiteDto[]>('/api/sites'),
    create: (input: SiteInput) => request<SiteDto>('/api/sites', { method: 'POST', body: input }),
    update: (id: string, input: SiteInput) => request<SiteDto>(`/api/sites/${id}`, { method: 'PUT', body: input }),
    remove: (id: string) => request<void>(`/api/sites/${id}`, { method: 'DELETE' }),
    rename: (id: string, name: string) =>
      request<{ id: string; name: string }>(`/api/sites/${id}/name`, { method: 'PATCH', body: { name } }),
  },

  providers: {
    list: () => request<ProviderDto[]>('/api/providers'),
    create: (input: ProviderInput) => request<ProviderDto>('/api/providers', { method: 'POST', body: input }),
    update: (id: string, input: ProviderInput) => request<ProviderDto>(`/api/providers/${id}`, { method: 'PUT', body: input }),
    remove: (id: string) => request<void>(`/api/providers/${id}`, { method: 'DELETE' }),
  },

  groups: {
    get: () => request<GroupsResponse>('/api/groups'),
    setCategory: (category: DeviceCategory, monitored: boolean) =>
      request<void>(`/api/groups/categories/${category}`, { method: 'PUT', body: { monitored } }),
    renameCategory: (category: DeviceCategory, label: string) =>
      request<{ category: DeviceCategory; label: string; defaultLabel: string }>(`/api/groups/categories/${category}/label`, { method: 'PUT', body: { label } }),
    create: (input: GroupInput) => request<CustomGroup>('/api/groups', { method: 'POST', body: input }),
    update: (id: string, input: GroupInput) => request<CustomGroup>(`/api/groups/${id}`, { method: 'PUT', body: input }),
    remove: (id: string) => request<void>(`/api/groups/${id}`, { method: 'DELETE' }),
  },

  /** Coletor de SO/atualizações (Configurações → Coletor de atualizações). */
  pcs: {
    get: () => request<PcStatus>('/api/pcs'),
    newKey: () => request<{ key: string }>('/api/pcs/key', { method: 'POST' }),
  },
  collector: {
    get: () => request<CollectorStatus>('/api/collector'),
    newKey: () => request<{ key: string }>('/api/collector/key', { method: 'POST' }),
    unlinked: () => request<UnlinkedMachine[]>('/api/inventory/unlinked'),
    removeMachine: (id: string) => request<void>(`/api/inventory/${id}`, { method: 'DELETE' }),
  },
  remote: {
    get: () => request<RemoteStatus>('/api/remote'),
    newKey: () => request<{ key: string }>('/api/remote/key', { method: 'POST' }),
    saveSettings: (s: RemoteSettings) => request<{ warning: string | null }>('/api/remote/settings', { method: 'PUT', body: JSON.stringify(s) }),
    session: (deviceId: string) => request<{ url: string }>(`/api/remote/devices/${deviceId}/session`, { method: 'POST' }),
    sessions: () => request<RemoteSessionView[]>('/api/remote/sessions'),
    unlinked: () => request<RemoteNodeView[]>('/api/remote/unlinked'),
  },
  devices: {
    list: (siteId?: string) =>
      request<DeviceDto[]>(siteId ? `/api/devices?siteId=${encodeURIComponent(siteId)}` : '/api/devices'),
    create: (input: DeviceInput) => request<DeviceDto>('/api/devices', { method: 'POST', body: input }),
    update: (id: string, input: DeviceInput) =>
      request<DeviceDto>(`/api/devices/${id}`, { method: 'PUT', body: input }),
    remove: (id: string) => request<void>(`/api/devices/${id}`, { method: 'DELETE' }),
    setEnabled: (id: string, enabled: boolean) =>
      request<{ id: string; enabled: boolean }>(`/api/devices/${id}/enabled`, { method: 'PATCH', body: { enabled } }),
    sensor: (id: string) => request<SensorConfig>(`/api/devices/${id}/sensor`),
    /** SO e atualizações pendentes (404 = o equipamento ainda não enviou dados do coletor). */
    inventory: (id: string) => request<InventoryView>(`/api/devices/${id}/inventory`),
    saveSensor: (id: string, input: SensorConfigInput) => request<void>(`/api/devices/${id}/sensor`, { method: 'PUT', body: input }),
    bulk: (siteId: string, devices: BulkDevice[]) =>
      request<BulkResult>('/api/devices/bulk', { method: 'POST', body: { siteId, devices } }),
    /** Muda o tipo (category) OU coloca no grupo da empresa (groupId) de vários equipamentos. */
    changeType: (ids: string[], target: { category: DeviceCategory } | { groupId: string }) =>
      request<{ updated: number }>('/api/devices/type', { method: 'POST', body: { ids, ...target } }),
  },

  servers: {
    config: (id: string) => request<ServerConfig>(`/api/servers/config/${id}`),
    saveConfig: (id: string, input: ServerConfigInput) => request<void>(`/api/servers/config/${id}`, { method: 'PUT', body: input }),
  },

  scans: {
    start: (siteId: string, target: string) => request<ScanView>('/api/scans', { method: 'POST', body: { siteId, target } }),
    get: (id: string) => request<ScanView>(`/api/scans/${id}`),
  },

  users: {
    list: () => request<UserDto[]>('/api/users'),
    create: (input: UserCreate) => request<UserDto>('/api/users', { method: 'POST', body: input }),
    update: (id: string, input: UserUpdate) => request<UserDto>(`/api/users/${id}`, { method: 'PUT', body: input }),
    resetPassword: (id: string, password: string) =>
      request<void>(`/api/users/${id}/password`, { method: 'POST', body: { password } }),
    remove: (id: string) => request<void>(`/api/users/${id}`, { method: 'DELETE' }),
  },

  directory: {
    get: () => request<DirectorySettingsView>('/api/settings/directory'),
    save: (s: DirectorySettings) => request<void>('/api/settings/directory', { method: 'PUT', body: s }),
    test: (settings: DirectorySettings, username: string, password: string) =>
      request<DirectoryTestResult>('/api/settings/directory/test', { method: 'POST', body: { settings, username, password } }),
  },

  branding: {
    get: () => request<Branding>('/api/branding', { silent401: true }),
    logoUrl: (v: number) => `/api/branding/logo?v=${v}`,
    upload: (file: File) => {
      const fd = new FormData();
      fd.append('file', file);
      return request<{ logoVersion: number }>('/api/settings/logo', { method: 'POST', body: fd });
    },
    removeLogo: () => request<void>('/api/settings/logo', { method: 'DELETE' }),
  },

  channels: {
    list: () => request<ChannelDto[]>('/api/channels'),
    create: (input: ChannelInput) => request<ChannelDto>('/api/channels', { method: 'POST', body: input }),
    update: (id: string, input: ChannelInput) =>
      request<ChannelDto>(`/api/channels/${id}`, { method: 'PUT', body: input }),
    remove: (id: string) => request<void>(`/api/channels/${id}`, { method: 'DELETE' }),
    test: (id: string) => request<ChannelTestResult>(`/api/channels/${id}/test`, { method: 'POST' }),
  },

  agents: {
    list: () => request<AgentDto[]>('/api/agents'),
    create: (name: string) => request<AgentCreated>('/api/agents', { method: 'POST', body: { name } }),
    remove: (id: string) => request<void>(`/api/agents/${id}`, { method: 'DELETE' }),
  },

  geocode: (q: string) => request<GeocodeResult[]>(`/api/geocode?q=${encodeURIComponent(q)}`),
  cep: (cep: string) => request<CepInfo>(`/api/cep/${encodeURIComponent(cep)}`),

  deviceImport: {
    templateUrl: '/api/devices/import/template',
    preview: (file: File, createSites: boolean) =>
      request<ImportPreview>('/api/devices/import/preview', { method: 'POST', body: importForm(file, createSites) }),
    run: (file: File, createSites: boolean) =>
      request<ImportResult>('/api/devices/import', { method: 'POST', body: importForm(file, createSites) }),
  },

  zabbix: {
    preview: (url: string, token: string) =>
      request<ZabbixPreview>('/api/zabbix/preview', { method: 'POST', body: { url, token } }),
    import: (body: ZabbixImportRequest) =>
      request<ZabbixImportResult>('/api/zabbix/import', { method: 'POST', body }),
  },

  maintenance: {
    list: () => request<MaintenanceDto[]>('/api/maintenance'),
    create: (input: MaintenanceInput) => request<{ id: string }>('/api/maintenance', { method: 'POST', body: input }),
    /** Ativa: encerra agora. Agendada/encerrada: exclui. */
    remove: (id: string) => request<void>(`/api/maintenance/${id}`, { method: 'DELETE' }),
  },
  traffic: {
    get: (deviceId: string, hours = 24) => request<TrafficDto>(`/api/devices/${deviceId}/traffic?hours=${hours}`),
    interfaces: (deviceId: string) => request<InterfacesDto>(`/api/devices/${deviceId}/interfaces`),
  },
  wifi: {
    settings: () => request<WifiSettings>('/api/wifi/settings'),
    saveSettings: (input: WifiSettingsInput) => request<WifiSettings>('/api/wifi/settings', { method: 'PUT', body: input }),
    sync: () => request<WifiSyncResult>('/api/wifi/sync', { method: 'POST' }),
    site: (siteId: string) => request<SiteWifi>(`/api/sites/${siteId}/wifi`),
    history: (siteId: string, hours = 24) => request<WifiHistory>(`/api/sites/${siteId}/wifi/history?hours=${hours}`),
    overview: () => request<SiteWifi[]>('/api/wifi/overview'),
    planImage: (plan: FloorPlan) => `/api/floorplans/${plan.id}/image?v=${encodeURIComponent(plan.updatedAt)}`,
    addPlan: (siteId: string, file: Blob, name: string) => {
      const fd = new FormData();
      fd.append('file', file, 'planta.png');
      fd.append('name', name);
      return request<FloorPlan>(`/api/sites/${siteId}/floorplans`, { method: 'POST', body: fd });
    },
    replaceImage: (planId: string, file: Blob) => {
      const fd = new FormData();
      fd.append('file', file, 'planta.png');
      return request<FloorPlan>(`/api/floorplans/${planId}/image`, { method: 'PUT', body: fd });
    },
    updatePlan: (planId: string, input: { name?: string; sortOrder?: number }) => request<FloorPlan>(`/api/floorplans/${planId}`, { method: 'PUT', body: input }),
    deletePlan: (planId: string) => request<void>(`/api/floorplans/${planId}`, { method: 'DELETE' }),
    place: (planId: string, items: { deviceId: string; x: number | null; y: number | null }[]) =>
      request<void>(`/api/floorplans/${planId}/aps`, { method: 'PUT', body: items }),
    limits: (deviceId: string, warnAbove: number | null, fullAbove: number | null) =>
      request<void>(`/api/devices/${deviceId}/wifi-limits`, { method: 'PUT', body: { warnAbove, fullAbove } }),
  },
  warranties: () => request<WarrantyDto[]>('/api/warranties'),
  licenses: {
    list: () => request<LicenseDto[]>('/api/licenses'),
    create: (input: LicenseInput) => request<LicenseDto>('/api/licenses', { method: 'POST', body: input }),
    update: (id: string, input: LicenseInput) => request<LicenseDto>(`/api/licenses/${id}`, { method: 'PUT', body: input }),
    remove: (id: string) => request<void>(`/api/licenses/${id}`, { method: 'DELETE' }),
  },
  firmware: {
    list: () => request<FirmwareBaseline[]>('/api/firmware'),
    create: (input: FirmwareInput) => request<FirmwareBaseline>('/api/firmware', { method: 'POST', body: input }),
    update: (id: string, input: FirmwareInput) => request<FirmwareBaseline>(`/api/firmware/${id}`, { method: 'PUT', body: input }),
    remove: (id: string) => request<void>(`/api/firmware/${id}`, { method: 'DELETE' }),
  },
  reports: {
    computers: () => request<ComputerReportRow[]>('/api/reports/computers'),
    network: () => request<NetworkReportRow[]>('/api/reports/network'),
    devices: (from: string, to: string) => request<PeriodReport<DeviceReportRow>>(`/api/reports/devices?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`),
    links: (from: string, to: string) => request<PeriodReport<LinkReportRow>>(`/api/reports/links?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`),
    outages: (from: string, to: string) => request<PeriodReport<OutageReportRow>>(`/api/reports/outages?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`),
    wifi: (from: string, to: string, site?: string) =>
      request<WifiReport>(`/api/reports/wifi?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}${site ? `&site=${encodeURIComponent(site)}` : ''}`),
  },
  sla: {
    report: (from: string, to: string) =>
      request<SlaReport>(`/api/sla/report?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`),
    settings: () => request<SlaSettings>('/api/sla/settings'),
    saveSettings: (input: SlaSettings) => request<SlaSettings>('/api/sla/settings', { method: 'PUT', body: input }),
    send: (from: string, to: string) =>
      request<ChannelTestResult>('/api/sla/report/send', { method: 'POST', body: { from, to } }),
  },

  outages: (days: number) => request<OutagesResponse>(`/api/outages?days=${days}`),

  settings: {
    get: () => request<Settings>('/api/settings'),
    update: (tenantName: string) => request<void>('/api/settings', { method: 'PUT', body: { tenantName } }),
    email: () => request<EmailSettings>('/api/settings/email'),
    saveEmail: (input: EmailSettingsInput) => request<void>('/api/settings/email', { method: 'PUT', body: input }),
    testEmail: (to: string) => request<ChannelTestResult>('/api/settings/email/test', { method: 'POST', body: { to } }),
    newTvToken: () => request<{ tvUrl: string }>('/api/settings/tv-token', { method: 'POST' }),
  },
};

function importForm(file: File, createSites: boolean): FormData {
  const f = new FormData();
  f.append('file', file);
  f.append('createSites', createSites ? 'true' : 'false');
  return f;
}

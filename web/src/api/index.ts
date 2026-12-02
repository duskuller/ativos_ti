// Endpoints da API (ver docs/api-contract.md).
import { request } from './client';
import type {
  AgentCreated, AgentDto, ChannelDto, ChannelInput, ChannelTestResult, DashboardSnapshot, DeviceDto,
  DeviceInput, GeocodeResult, GroupInput, GroupsResponse, CustomGroup, DeviceCategory, Me, OutagesResponse, Settings, SiteDto, SiteInput, ZabbixImportRequest,
  ZabbixImportResult, ZabbixPreview,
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

  groups: {
    get: () => request<GroupsResponse>('/api/groups'),
    setCategory: (category: DeviceCategory, monitored: boolean) =>
      request<void>(`/api/groups/categories/${category}`, { method: 'PUT', body: { monitored } }),
    create: (input: GroupInput) => request<CustomGroup>('/api/groups', { method: 'POST', body: input }),
    update: (id: string, input: GroupInput) => request<CustomGroup>(`/api/groups/${id}`, { method: 'PUT', body: input }),
    remove: (id: string) => request<void>(`/api/groups/${id}`, { method: 'DELETE' }),
  },

  devices: {
    list: (siteId?: string) =>
      request<DeviceDto[]>(siteId ? `/api/devices?siteId=${encodeURIComponent(siteId)}` : '/api/devices'),
    create: (input: DeviceInput) => request<DeviceDto>('/api/devices', { method: 'POST', body: input }),
    update: (id: string, input: DeviceInput) =>
      request<DeviceDto>(`/api/devices/${id}`, { method: 'PUT', body: input }),
    remove: (id: string) => request<void>(`/api/devices/${id}`, { method: 'DELETE' }),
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

  zabbix: {
    preview: (url: string, token: string) =>
      request<ZabbixPreview>('/api/zabbix/preview', { method: 'POST', body: { url, token } }),
    import: (body: ZabbixImportRequest) =>
      request<ZabbixImportResult>('/api/zabbix/import', { method: 'POST', body }),
  },

  outages: (days: number) => request<OutagesResponse>(`/api/outages?days=${days}`),

  settings: {
    get: () => request<Settings>('/api/settings'),
    update: (tenantName: string) => request<void>('/api/settings', { method: 'PUT', body: { tenantName } }),
    newTvToken: () => request<{ tvUrl: string }>('/api/settings/tv-token', { method: 'POST' }),
  },
};

# Contrato da API (NetMap.Server)

JSON em camelCase; enums como texto (ex.: `"Down"`, `"Printer"`). Datas ISO-8601 (UTC).
Autenticação por cookie (`POST /api/auth/login`). Respostas 401 quando não logado.
Rotas `/api/agent/*` usam o cabeçalho `X-Agent-Key` em vez de cookie.

Segurança: chamadas POST/PUT/PATCH/DELETE em `/api` e conexões em `/hubs` vindas de outra origem recebem `403 {error}`.
Login pode responder `429` (muitas tentativas por IP ou por e-mail); geocode, prévia do Zabbix e teste de canal podem
responder `429` (limite por empresa); `/api/agent/report` responde `413` acima de 50 000 leituras.
Erros de validação: `400 {error: "mensagem em pt-BR"}`.

## Enums
- `DeviceStatus`: `Unknown | Up | Degraded | Down | Unreachable`
- `SiteStatus`: `Unknown | Ok | Warning | LinkDown`
- `DeviceCategory`: `Link | Firewall | Switch | Printer | IpPhone | AccessPoint | Camera | Server | Other | Desktop | Scale | BarcodeReader | Tv`
  (rótulos: Links, Firewalls / Roteadores, Switches, Impressoras, Telefones IP, Antenas / Wi-Fi, Câmeras IP, Servidores, Outros,
  Desktops, Balanças, Leitores de código de barras, TVs). Agentes recebem os 4 últimos como `Other` (compatibilidade).
- `CheckMethod`: `Auto | Icmp | Tcp`
- `ChannelType`: `Email | Teams`
- `UserRole`: `Admin | Viewer`

## Autenticação
- `POST /api/auth/login` `{email, password}` → `200 {name, email, role, tenantName, mustChangePassword}` | `401`
- `POST /api/auth/logout` → `204`
- `GET /api/auth/me` → `200 {name, email, role, tenantName, mustChangePassword}` | `401`
- `POST /api/auth/password` `{currentPassword, newPassword}` → `204` | `400 {error}` (senha atual errada, nova senha fraca
  ou igual) | `403` (sessão da TV) | `429`. Regras: ≥ 10 caracteres, não repetitiva, sem o e-mail, sem sequências comuns.
  Troca o carimbo de segurança do usuário: as outras sessões dele são encerradas (em até 30 s).
  Se `mustChangePassword` for true, o frontend leva o usuário para `/minha-senha` antes de qualquer outra tela.
- `GET /api/tv/enter?k=TOKEN[&visao=destaques|completa|mapa]` → define cookie de visualização (papel Viewer) e redireciona para `/tv`.
  A rota `/tv` do frontend mostra o painel em tela cheia, sem menu. Se `/api/dashboard` der 401 e a URL tiver `?k=`,
  o frontend redireciona para `/api/tv/enter?k=...`.

## Painel (tempo real)
- `GET /api/dashboard` → `DashboardSnapshot`
- SignalR em `/hubs/status`: evento `"snapshot"` com o mesmo `DashboardSnapshot` sempre que algo muda.

```ts
DashboardSnapshot {
  tenantName: string; generatedAt: string;
  agent: { anyAgent: boolean; online: boolean; lastSeen: string | null };
  totals: { devices: number; up: number; problems: number; unreachable: number; sitesLinkDown: number };
  sites: SiteView[]; categories: CategoryView[]; recentEvents: EventView[];
  groups: GroupDef[];          // grupos MONITORADOS, na ordem de exibição (tipos padrão, depois os da empresa)
}
GroupDef { key: string /* "Printer" ou "g:<guid>" */; label: string; icon: string; custom: boolean }
SiteView { id; name; city; state; lat: number|null; lon: number|null; isHq: boolean;
  status: SiteStatus; linkStatus: DeviceStatus|null; linkLatencyMs: number|null; linkLossPercent: number|null;
  linkDownSince: string|null; total; up; problems; unreachable;
  groups: SiteGroupView[];     // subcategorias da loja (só as que ela tem), na ordem de GroupDef
  items: SiteItemView[] }      // equipamentos da loja com problema (Down/Degraded), porta de entrada primeiro
SiteGroupView { key; total; up; problems; unreachable; status: DeviceStatus /* pior estado do grupo */ }
SiteItemView { deviceId; name; sector: string|null; ip; groupKey; status: DeviceStatus; reason: string|null; since: string;
  isCritical: boolean; isGateway: boolean }
CategoryView { category: DeviceCategory; key: string; label: string; icon: string; total; up; problems; unreachable; items: ProblemView[] }
ProblemView { deviceId; siteId; siteName; sector: string|null; deviceName; ip; status: DeviceStatus;
  reason: string|null; since: string; isCritical: boolean }
EventView { at /* início do problema */; siteName; deviceName; status: DeviceStatus; reason: string|null; ended: boolean; endedAt: string|null }
```
Regras de exibição: `problems` = Down + Degraded. `Unreachable` = cinza ("sem acesso", atrás de link fora).
Se `agent.anyAgent && !agent.online` → faixa vermelha "Monitoramento parado". Se `!agent.anyAgent` → aviso
"Nenhum agente instalado" com link para o cadastro de agentes.

## Unidades
- `GET /api/sites` → `SiteDto[]`
- `POST /api/sites` `SiteInput` → `SiteDto`; `PUT /api/sites/{id}` `SiteInput` → `SiteDto`; `DELETE /api/sites/{id}` → `204`
- `PATCH /api/sites/{id}/name` `{name}` → `200 {id, name}` | `400 {error}` — renomear loja (Admin). 1–40 caracteres, espaços
  extras removidos, sem repetir outra loja (ignora maiúsculas/acentos): erros "Informe um nome", "Use no máximo 40 caracteres",
  "Já existe uma loja com esse nome". TV e avisos passam a usar o novo nome.
```ts
SiteDto { id; name; city; state; address; latitude; longitude; isHeadquarters: boolean;
  gatewayDeviceId: string|null; deviceCount: number }
SiteInput { name; city?; state?; address?; latitude?; longitude?; isHeadquarters: boolean; gatewayDeviceId?: string|null }
```

## Equipamentos
- `GET /api/devices?siteId=` → `DeviceDto[]` (siteId opcional)
- `POST /api/devices` `DeviceInput` → `DeviceDto`; `PUT /api/devices/{id}`; `DELETE /api/devices/{id}`
```ts
DeviceDto { id; siteId; siteName; name; sector; ip; category; method; tcpPort: number|null; isCritical; enabled;
  snmpEnabled; snmpCommunity: string|null; snmpVersion: number; uplinkSwitchId: string|null; uplinkPort: string|null;
  isGateway: boolean; status: DeviceStatus; reason: string|null; since: string|null; latencyMs: number|null;
  lossPercent: number|null; details: { printerAlerts?: string[]; supplies?: {name: string; percent: number|null}[];
  portDiagnosis?: string } | null;
  groupId: string|null; monitored: boolean /* false = tipo/grupo desligado em "O que monitorar" ou equipamento inativo */ }
DeviceInput { siteId; name; sector?; ip; category; method; tcpPort?; isCritical; enabled; snmpEnabled;
  snmpCommunity?; snmpVersion; uplinkSwitchId?; uplinkPort?; isGateway: boolean; groupId?: string|null }
```
`isGateway: true` marca o equipamento como "porta de entrada" (link/roteador) da unidade.

## O que monitorar (Configurações)
- `GET /api/groups` →
```ts
{ categories: { category: DeviceCategory; label; icon; monitored: boolean; deviceCount: number }[];   // na ordem de exibição
  custom: { id; name; icon; monitored: boolean; deviceCount: number }[];
  icons: string[] }   // ícones permitidos para grupos da empresa
```
- `PUT /api/groups/categories/{category}` `{monitored}` → `204` (liga/desliga um tipo padrão)
- `POST /api/groups` `{name, icon, monitored?}` → grupo criado | `400 {error}` ("Informe um nome", "Já existe um grupo com esse nome")
- `PUT /api/groups/{id}` `{name, icon, monitored}` → grupo; `DELETE /api/groups/{id}` → `204` (equipamentos voltam ao tipo deles)
Desligado = os equipamentos não são verificados pelo agente e não aparecem no painel (continuam cadastrados).

## Avisos (canais)
- `GET /api/channels` → `ChannelDto[]`; `POST`, `PUT /{id}`, `DELETE /{id}`
- `POST /api/channels/{id}/test` → `{ ok: boolean; error: string|null }`
```ts
ChannelDto { id; type: ChannelType; name; target; enabled }   // Email: destinatários separados por vírgula; Teams: URL do webhook
```

## Agentes
- `GET /api/agents` → `{ id; name; keyPrefix; lastSeen: string|null; version: string|null; online: boolean }[]`
- `POST /api/agents` `{name}` → `{ id; name; key }` (a chave só aparece nesta resposta)
- `DELETE /api/agents/{id}` → `204`

## Geolocalização
- `GET /api/geocode?q=` (endereço ou CEP) → `{ label: string; lat: number; lon: number }[]`

## Importação do Zabbix
- `POST /api/zabbix/preview` `{url, token}` →
```ts
{ version: string;
  groups: { groupId; name; hostCount; existingSiteId: string|null; lat: number|null; lon: number|null }[];
  hosts: { hostId; name; ip; groupIds: string[]; suggestedCategory: DeviceCategory; snmpEnabled: boolean;
           snmpCommunity: string|null; alreadyImported: boolean }[] }
```
- `POST /api/zabbix/import`
```ts
{ sites: { groupId; name; latitude?; longitude? }[];
  devices: { hostId; groupId; name; ip; category; sector?; snmpEnabled; snmpCommunity? }[] }
→ { sitesCreated: number; devicesCreated: number }
```

## Histórico
- `GET /api/outages?days=30` →
```ts
{ items: { id; siteName; deviceName; ip; category; status; reason; startedAt; endedAt: string|null; durationSeconds: number }[];
  availability: { siteId; siteName; percent: number }[] }   // disponibilidade do link da unidade no período
```

## Configurações
- `GET /api/settings` → `{ tenantName; tvUrl }`
- `PUT /api/settings` `{ tenantName }` → `204`
- `POST /api/settings/tv-token` → `{ tvUrl }` (gera nova chave, invalidando o link antigo)

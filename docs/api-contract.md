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
- `DeviceCategory`: `Link | Firewall | Switch | Printer | IpPhone | AccessPoint | Camera | Server | Other | Desktop | Scale | BarcodeReader | Tv | Ups | FiscalSat | Pos | Recorder | TimeClock | AccessControl | TemperatureSensor | Radio | Pbx | Storage | Notebook`
  (novos rótulos: Nobreaks, SAT / NFC-e, PDVs / Caixas, DVR / NVR, Relógios de ponto, Controle de acesso, Sensores de temperatura,
  Rádios / enlaces, Centrais telefônicas (PABX), Storage / NAS, Notebooks; ícones: battery, receipt, pos, recorder, clock, door, thermometer, antenna, pbx, database, laptop)
  (rótulos: Links, Firewalls / Roteadores, Switches, Impressoras, Telefones IP, Antenas / Wi-Fi, Câmeras IP, Servidores, Outros,
  Desktops, Balanças, Leitores de código de barras, TVs). Agentes recebem os 4 últimos como `Other` (compatibilidade).
- `CheckMethod`: `Auto | Icmp | Tcp`
- `ChannelType`: `Email | Teams | Telegram`
- `AlertLevel` (níveis de aviso): `Critical` (link fora, equipamento crítico fora, monitoramento parado) | `High` (qualquer outro equipamento fora) | `Warning` (impressora sem papel/toner, link lento ou com perda)
- `UserRole`: `Admin | Viewer`

## Autenticação
- `POST /api/auth/login` `{email, password}` → `200 {name, email, role, tenantName, mustChangePassword}` | `401`
- `POST /api/auth/logout` → `204`
- `GET /api/auth/me` → `200 {name, email, role, tenantName, mustChangePassword, source: "Local"|"Directory", categoryLabels?: {[category]: string}, version: string /* versão do servidor, ex. "1.1.4" (menu) */}` | `401`
  (`categoryLabels` = só os tipos que a empresa renomeou; o login devolve o mesmo corpo)
- `POST /api/auth/password` `{currentPassword, newPassword}` → `204` | `400 {error}` (senha atual errada, nova senha fraca
  ou igual) | `403` (sessão da TV) | `429`. Regras: ≥ 10 caracteres, não repetitiva, sem o e-mail, sem sequências comuns.
  Troca o carimbo de segurança do usuário: as outras sessões dele são encerradas (em até 30 s).
  Se `mustChangePassword` for true, o frontend leva o usuário para `/minha-senha` antes de qualquer outra tela.
  O servidor também garante isso: enquanto `mustChangePassword` for true, qualquer rota de `/api` fora de `/api/auth/*`
  e `/api/branding*` (e o hub `/hubs/status`) responde `403 {error}`.
- `GET /api/tv/enter?k=TOKEN[&visao=destaques|completa|mapa|wifi]` → define cookie de visualização (papel Viewer) e redireciona para `/tv`.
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
  servers: ServerView[];       // servidores em destaque (tipo Servidores ou com serviços), problemas primeiro
  sla?: SlaIncidentRow[] | null; // quadro "SLA · prazos": até 5 incidentes abertos, vencimento mais próximo primeiro; só vem quando Configurações → SLA tem "mostrar na TV" ligado (senão ausente/null)
  slaOpenTotal?: number | null;  // total de incidentes abertos (todos, não só os 5 da lista); null quando o quadro está desligado
  slaOpenLate?: number | null;   // quantos desses já venceram
  hasWifiMap?: boolean;          // alguma planta com antena posicionada: mostra a visão "Wi-Fi" (painel e TV)
}
ServerView { deviceId; name; ip; siteId; siteName; status: DeviceStatus; reason: string|null; since; isCritical;
  services: { name; port; up: boolean; latencyMs: number|null }[];     // estado atual de cada serviço (vazio se o servidor está fora)
  configuredServices: string[];                                       // "SQL Server (1433)"…
  resources: { cpuPercent: number|null; memoryPercent: number|null; disks: { name; percent; totalGb: number|null }[]; at } | null;
  limits: { cpuPercent; memoryPercent; diskPercent } | null }         // null = não monitora recursos
GroupDef { key: string /* "Printer" ou "g:<guid>" */; label: string; icon: string; custom: boolean }
SiteView { id; name; city; state; lat: number|null; lon: number|null; isHq: boolean;
  status: SiteStatus;
  linkStatus: DeviceStatus|null;   // combinado dos links MONITORADOS: todos Down = Down; algum Down/Degraded = Degraded; null = sem link
  linkLatencyMs: number|null; linkLossPercent: number|null;   // do primeiro link no ar (principal primeiro); sem nenhum no ar, do primeiro link
  linkDownSince: string|null;      // só com todos os links fora: quando caiu o último
  total; up; problems; unreachable;
  groups: SiteGroupView[];     // subcategorias da filial (só as que ela tem), na ordem de GroupDef
  items: SiteItemView[];       // equipamentos da filial com problema (Down/Degraded), links primeiro
  links: SiteLinkView[];       // links monitorados da filial (principais primeiro, depois por nome)
  backupNote: string|null }    // "Funcionando no backup (Operadora)" (ou "Funcionando no backup" sem operadora): nenhum link
                               // principal no ar, algum backup no ar e algum link Down; senão null
  // + maintenanceUntil: string|null — filial inteira em manutenção programada até esta hora (ver Manutenções)
  // + wifi?: SiteWifiView|null — antenas com leitura recente (até 20 min); null = filial sem antena lida
SiteWifiView { clients: number /* aparelhos somados */; aps: number; fullAps: string[] /* antenas acima do limite "cheia", mais cheia primeiro */ }
SiteLinkView { deviceId; name; provider: string|null /* nome da operadora cadastrada */; role: LinkRole; status: DeviceStatus;
  bandwidthMbps: number|null /* velocidade contratada */;
  inMbps: number|null; outMbps: number|null; inPercent: number|null; outPercent: number|null; // tráfego: só link no ar com medição de até 5 min
  trafficFull: boolean /* aviso "link quase cheio" ativo (fora de manutenção) */ }
SiteGroupView { key; total; up; problems; unreachable; status: DeviceStatus /* pior estado do grupo */ }
SiteItemView { deviceId; name; sector: string|null; ip; groupKey; status: DeviceStatus; reason: string|null; since: string;
  isCritical: boolean; isGateway: boolean /* o equipamento é um link da filial (nome antigo mantido) */;
  maintenanceUntil: string|null /* em manutenção (dele ou da filial) até esta hora */ }
CategoryView { category: DeviceCategory; key: string; label: string; icon: string; total; up; problems; unreachable; items: ProblemView[] }
ProblemView { deviceId; siteId; siteName; sector: string|null; deviceName; ip; status: DeviceStatus;
  reason: string|null; since: string; isCritical: boolean; maintenanceUntil: string|null }
EventView { at /* início do problema */; siteName; deviceName; status: DeviceStatus; reason: string|null; ended: boolean; endedAt: string|null }
```
Regras de exibição: `problems` = Down + Degraded. `Unreachable` = cinza ("sem acesso", atrás de link fora: só quando TODOS
os links monitorados da filial estão fora). Filial com algum link fora e outro no ar = `Warning` (Atenção), nunca `LinkDown`.
Se `agent.anyAgent && !agent.online` → faixa vermelha "Monitoramento parado". Se `!agent.anyAgent` → aviso
"Nenhum agente instalado" com link para o cadastro de agentes.

## Unidades
- `GET /api/sites` → `SiteDto[]`
- `POST /api/sites` `SiteInput` → `SiteDto`; `PUT /api/sites/{id}` `SiteInput` → `SiteDto`; `DELETE /api/sites/{id}` → `204`
- `PATCH /api/sites/{id}/name` `{name}` → `200 {id, name}` | `400 {error}` — renomear filial (Admin). 1–60 caracteres (também no cadastro `POST/PUT /api/sites`), espaços
  extras removidos, sem repetir outra filial (ignora maiúsculas/acentos): erros "Informe um nome", "Use no máximo 60 caracteres",
  "Já existe uma filial com esse nome". TV e avisos passam a usar o novo nome.
```ts
SiteDto { id; name; city; state; address; latitude; longitude; isHeadquarters: boolean;
  gatewayDeviceId: string|null;   // LEGADO: link principal da filial (1º principal por nome, senão o 1º link)
  deviceCount: number;
  linkProvider: string|null }     // LEGADO: operadora desse link (cadastro); se ele não tiver, o texto antigo da filial
SiteInput { name; city?; state?; address?; latitude?; longitude?; isHeadquarters: boolean;
  gatewayDeviceId?: string|null;  // LEGADO (formulário antigo): se vier, esse equipamento passa a ser link da filial; nunca desmarca outros
  linkProvider?: string|null }    // LEGADO: ignorado na gravação
```
Os links da filial ficam no **equipamento** (`isGateway`, abaixo) e a operadora em `/api/providers`. Uma filial pode ter vários
links (principal e backup).

## Equipamentos
- `GET /api/devices?siteId=` → `DeviceDto[]` (siteId opcional)
- `POST /api/devices` `DeviceInput` → `DeviceDto`; `PUT /api/devices/{id}`; `DELETE /api/devices/{id}`
```ts
DeviceDto { id; siteId; siteName; name; sector; ip; category; method; tcpPort: number|null; isCritical; enabled;
  snmpEnabled; snmpCommunity: string|null; snmpVersion: number; uplinkSwitchId: string|null; uplinkPort: string|null;
  isGateway: boolean; status: DeviceStatus; reason: string|null; since: string|null; latencyMs: number|null;
  lossPercent: number|null; details: { printerAlerts?: string[]; supplies?: {name: string; percent: number|null}[];
  portDiagnosis?: string } | null;
  groupId: string|null; monitored: boolean /* false = tipo/grupo desligado em "O que monitorar" ou equipamento inativo */;
  linkProviderId: string|null; linkRole: LinkRole; circuitId: string|null; bandwidthMbps: number|null;
  mayBeOff: boolean /* "Pode ficar desligado" */;
  inventory?: InventorySummary|null /* dados do coletor de atualizações; null = PC ainda não enviou */;
  remote?: RemoteSummary|null /* acesso remoto; null = agente remoto não instalado (ou recurso desligado) */ }
RemoteSummary { online: boolean; loggedUser: string|null; lastSeenAt: string|null; inUseBy: string|null /* técnico em sessão agora */ }
InventorySummary { os: string|null /* "Windows 11 Pro 23H2" */; osBuild: string|null; pending: number /* sem definições de antivírus */;
  security: number; apps: number; rebootPending: boolean; collectedAt: string; stale: boolean /* coleta com mais de 3 dias */;
  hasErrors: boolean; appsAvailable: boolean /* false = winget indisponível */ }
DeviceInput { siteId; name; sector?; ip; category; method; tcpPort?; isCritical; enabled; snmpEnabled;
  snmpCommunity?; snmpVersion; uplinkSwitchId?; uplinkPort?; isGateway: boolean; groupId?: string|null;
  linkProviderId?: string|null; linkRole?: LinkRole /* padrão "Primary" */; circuitId?: string|null /* até 60 */;
  bandwidthMbps?: number|null /* 1–100000 */; mayBeOff?: boolean;
  serialNumber?: string /* até 60; ausente = mantém, "" = limpa */; warrantyUntil?: string /* "aaaa-mm-dd"; ausente = mantém, "" = limpa */ }
// DeviceDto também traz serialNumber: string|null e warrantyUntil: string|null ("aaaa-mm-dd").
// Velocidade do link: DeviceInput.trafficInterface?: string (porta, até 80; ausente = mantém, "" = não mede) e
// trafficDeviceId?: string|null (equipamento com SNMP onde ler; null/o próprio id = o próprio link). DeviceDto traz os dois.
LinkRole = "Primary" | "Backup"   // Principal | Backup (só cadastro: não diz por onde passa o tráfego)
```
`isGateway: true` = o equipamento é um **link da filial** ("Link da filial" na tela; nome antigo "porta de entrada"). Uma filial
pode ter vários. Os campos de link só valem com `isGateway: true`; com `false` são limpos (sem operadora, `Primary`, sem circuito e
velocidade). Ao marcar `isGateway` o servidor guarda desde quando o equipamento é link (não exposto; usado no relatório de SLA e
no Histórico); ao desmarcar, apaga. `mayBeOff: true` = **"Pode ficar desligado"** (notebooks e similares): `Down` aparece
como `Unknown` no painel/TV (cinza "Desligado" nas telas, não conta como problema), não gera aviso nem incidente de SLA;
`Degraded` continua normal. Nunca vale para link (`isGateway: true` força `false`). Sem o campo: equipamento novo da categoria
`Notebook` (e importado do Zabbix como notebook) = `true`, outro novo = `false`, existente mantém o valor. Erros: "Operadora não encontrada", "Circuito: use no máximo 60 caracteres", "Velocidade entre 1 e 100000 Mb".

## Manutenções (menu Manutenções)
Janela de manutenção programada: **filial inteira** (`siteId`) **ou** um equipamento (`deviceId`). Enquanto ativa
(`startsAt` ≤ agora < `endsAt`): quedas não geram aviso nem incidente de SLA (incidente já aberto segue normal), o painel/TV
marcam a filial (`SiteView.maintenanceUntil`) e os itens (`SiteItemView/ProblemView.maintenanceUntil`), e filial em manutenção
não vira manchete na visão Destaques. Quando a janela termina (ou é encerrada), quem continuar `Down`/`Degraded` ganha aviso
"Continua fora após a manutenção – {nome}" / "Com problema após a manutenção – {nome}" e incidente de SLA (serviço
`MaintenanceWatcher`, a cada minuto).
- `GET /api/maintenance` (qualquer usuário) → `MaintenanceDto[]`: ativas, agendadas e encerradas nos últimos 30 dias.
- `POST /api/maintenance` (admin) `MaintenanceInput` → `{ id }`. Erros: "Escolha uma filial OU um equipamento.", "O fim da
  manutenção precisa ser depois do início.", "Esse período já terminou.", "A manutenção pode durar no máximo 31 dias.",
  "Informe o motivo da manutenção." (motivo até 200). Início no passado vira "agora".
- `DELETE /api/maintenance/{id}` (admin): ativa = encerra agora (`endsAt` = agora); agendada/encerrada = exclui. 204.
```ts
MaintenanceInput { siteId: string|null; deviceId: string|null; startsAt: string; endsAt: string; reason: string }
MaintenanceDto { id; siteId: string|null; deviceId: string|null; target: string /* nome da filial ou do equipamento */;
  siteName: string|null; startsAt; endsAt; reason; createdBy: string|null; createdAt; state: "Active"|"Scheduled"|"Ended" }
```

## Garantias e licenças (menu Garantias e licenças)
Garantia = `warrantyUntil` do equipamento; licenças = cadastro próprio. Aviso pelos canais (tipo novo de aviso, nível
**Atenção**; já vencida = **Alto**) com 60, 30 e 7 dias e no dia/depois do vencimento, uma vez por marco (pular marcos avisa só
o atual; mudar a data recomeça). "Hoje" = fuso da empresa (o do SLA). Verificação a cada hora (`ExpiryWatcher`).
Títulos: "Garantia vence em 30 dias – {equipamento}", "Licença vencida há 2 dias – {nome}".
- `GET /api/warranties` (qualquer usuário) → `WarrantyDto[]` (equipamentos com garantia, vencimento mais próximo primeiro).
- `GET /api/licenses` (qualquer usuário) → `LicenseDto[]`; `POST /api/licenses` / `PUT /api/licenses/{id}` (admin)
  `LicenseInput` → `LicenseDto`; `DELETE /api/licenses/{id}` (admin) → 204.
```ts
WarrantyDto { deviceId; name; ip; siteId; siteName; category; serialNumber: string|null; warrantyUntil: string; daysLeft: number }
LicenseInput { name /* 1–120 */; vendor: string|null /* até 80 */; quantity: number|null; expiresAt: string /* "aaaa-mm-dd" */; notes: string|null /* até 500 */ }
LicenseDto { id; name; vendor; quantity; expiresAt; notes; daysLeft: number /* negativo = vencida */ }
```

## Coletor de atualizações (SO e atualizações pendentes dos PCs)
Script PowerShell (`deploy/coletor/`) agendado em cada PC Windows (tarefa "Ativos TI - Coletor", SYSTEM, 1x/dia + na
inicialização). Não é o agente: só lê a própria máquina e envia.
- `POST /api/inventory/report` — header `X-Collector-Key` (chave do coletor, uma por empresa; ≠ chave do agente), corpo até 512 KB,
  limite 120/min por IP → `{ linked: boolean, pending: number }`; 401 chave inválida, 400 JSON/hostname inválido, 413 grande demais.
```ts
InventoryReport { hostname /* obrigatório, ^[A-Za-z0-9][A-Za-z0-9_.-]{0,62}$ */; domain?; ips?: string[];
  os?: { caption?; version?; build?; displayVersion?; architecture?; lastBootAt? };
  updates?: { title; kb?; categories?: string[]; severity?; isDriver?: boolean; sizeMb?; releasedAt? }[] /* até 1000 */;
  apps?: { name; id?; currentVersion?; availableVersion? }[] | null /* winget; null = indisponível; até 1000 */;
  rebootPending?; officeVersion?; officeChannel?; lastUpdateInstalledAt?; collectorVersion?; errors?: string[];
  lastLogon?: { user?; at?; currentUser? }            /* coletor 1.1.0+: perfil usado por último + logado agora */;
  disks?: { drive; label?; sizeGb?; freeGb? }[]        /* coletor 1.2.0+: discos locais, até 26 */;
  security?: { antivirusName?; antivirusEnabled?; realTimeProtection?; signaturesUpToDate?; signaturesUpdatedAt?;
               firewallEnabled?; firewallOffProfiles?: string[]; bitLockerOn?; bitLockerStatus? } /* 1.2.0+; null = não sabe */;
  hardware?: { manufacturer?; model?; serialNumber?; memoryGb?; cpu?; osInstalledAt?; biosVersion? } /* 1.2.0+ */ }
```
**Disco quase cheio** (`MachineHealth`): disco com 90%+ usado entra em alerta e gera aviso `DiskFull` (nível **Atenção**,
assunto `disk:{HOST}:{letra}`); só volta (`DiskOk`) abaixo de 85%. O estado fica em `detail.disksAlerted`; coleta sem `disks`
(coletor antigo) não mexe nele. **Proteção com problema** = antivírus desligado, tempo real desligado, vacinas desatualizadas
(`signaturesUpToDate=false` ou mais de 3 dias) ou firewall desligado; BitLocker aparece à parte.
Cada relatório substitui o anterior do mesmo hostname (normalizado: maiúsculo, sem domínio). Vínculo com o equipamento: 1º pelo
**IP**, 2º pelo endereço cadastrado igual ao hostname, 3º pelo **nome** do equipamento; sem nenhum, mantém o vínculo anterior
se o equipamento ainda existe. O servidor classifica (`InventoryRules.Classify`): `UpdateKind` = `Security | Critical | Office |
Driver | Feature | Definition | Other`.
Admin:
- `GET /api/devices/{id}/inventory` → `InventoryView { id; deviceId; deviceName; siteName; hostname; domain; ips; summary: InventorySummary;
  detail: { os; updates: PendingUpdate[]; apps; officeVersion; officeChannel; lastUpdateInstalledAt; errors; lastLogon; disks; security;
  hardware; disksAlerted }; collectorVersion }`;
  404 "Este equipamento ainda não enviou dados do coletor."
  `PendingUpdate { title; kb; kind: UpdateKind; isSecurity; severity; sizeMb; releasedAt; categories }`
- `GET /api/inventory/unlinked` → `{ id; hostname; domain; ips; os; pending; collectedAt }[]` (PCs sem equipamento correspondente)
- `DELETE /api/inventory/{id}` (some da lista; volta na próxima coleta se o coletor continuar instalado)
- `GET /api/collector` → `{ configured; keyPrefix; keyCreatedAt; serverUrl; machines; last24h; unlinked }`
- `POST /api/collector/key` → `{ key }` (`atc_` + 48 hex; mostrada uma vez; trocar invalida a anterior) — legado; a tela usa `/api/pcs/key`

## Relatórios (menu Relatórios) — Admin
- `GET /api/reports/computers` → `ComputerReportRow[]` (desktops, notebooks e servidores cadastrados + PCs do coletor sem cadastro):
  `{ deviceId; name; siteName; sector; ip; category; registered; status; mayBeOff; osLabel; osBuild; osUnsupported; lastBootAt;
  daysSinceBoot; pending; security; rebootPending; lastUpdateInstalledAt; lastLogonUser; lastLogonAt; currentUser; lastOnlineAt;
  daysOffline; collectedAt; collectorStale; remoteInstalled; remoteOnline; disks; fullestDrive; fullestUsedPercent; fullestFreeGb;
  disksFull; antivirusName; protectionIssues: string[]|null; bitLockerOn; firewallEnabled; hardware }`.
  Último logon = mais recente entre o coletor e o último usuário visto pelo acesso remoto (`RemoteNodes.LastLoggedUser/At`).
- `GET /api/reports/devices?from&to`, `/links?from&to`, `/outages?from&to` (datas `AAAA-MM-DD`, mesmas regras do SLA) →
  `PeriodReport<T> { from; to; unmonitoredHours; rows: T[]; truncated }`. Disponibilidade sem o tempo de monitoramento parado;
  `null` = não medido ("pode ficar desligado", desativado ou sem dados). Ocorrências: quedas e lentidões, mais recentes primeiro, até 5000.

- `GET /api/reports/network` → `NetworkReportRow[]` (aba Rede: links, firewalls, switches, antenas, rádios, nobreaks, storage, PABX,
  gravadores e qualquer outro não-computador com leitura de sistema): `{ id; name; siteName; sector; ip; category; enabled; status;
  snmpEnabled; description; model; firmware; bootAt; daysSinceBoot; sysInfoAt; noSnmpData; recommended; baselineMatch;
  firmwareCheck: NoBaseline|Unknown|UpToDate|Outdated|Newer }`. `noSnmpData` = SNMP ativo sem leitura nas últimas 24 h.
  Versão recomendada = regra cujo `match` aparece no modelo ou na descrição (a mais longa vence); "6.6.77.15382" com recomendada
  "6.6.77" = em dia. "Sem reiniciar" na tela = 90+ dias.
- Versões recomendadas: `GET /api/firmware` → `{id, match, recommended, notes, updatedAt}[]`; `POST /api/firmware`,
  `PUT /api/firmware/{id}` `{match, recommended, notes?}` → item | `400 {error}` | `409` (modelo repetido); `DELETE /api/firmware/{id}` → `204`.

## Computadores (Configurações → Computadores (GPO)) — Admin
Uma chave só para o coletor e o acesso remoto: `atp_` + 48 hex, gravada (mesmo hash) em `Tenant.CollectorKeyHash` e
`Tenant.RemoteKeyHash`, então vale em `X-Collector-Key` e em `X-Remote-Key`. Gerar invalida as chaves antigas `atc_`/`atr_`.
Script único dos PCs: `deploy/computadores/instalar-pc.ps1` (chama `install-coletor.ps1` e `install-remoto.ps1`).
- `GET /api/pcs` → `{ configured /* chave atp_ em uso nos dois */; keyPrefix; keyCreatedAt; serverUrl; oldKeys /* há chave atc_/atr_ */;
  computers; collecting /* coletas nas últimas 24 h */; collectorUnlinked; remoteEnabled; remoteInstalled; remoteOnline }`
- `POST /api/pcs/key` → `{ key }` (mostrada uma vez)

## Acesso remoto (Configurações → Acesso remoto) — MeshCentral por trás
Ligado só com `Remote:Enabled|PublicUrl|InternalUrl|LoginKeyHex` válidos (escritos por `deploy/remoto/install-meshcentral.ps1`).
O servidor sincroniza com o MeshCentral a cada 30 s (`RemoteStatusPoller`); as telas só leem o banco.
- `POST /api/remote/enroll` — instalador do PC (GPO), header `X-Remote-Key` (`atr_...`), corpo `{ hostname, domain?, ips?: string[] }`
  → `{ install: boolean, reason: string|null, agentUrl?: string, meshIdHex?: string }`. `install:false` + reason
  "Computador não cadastrado no Ativos TI" quando nenhum equipamento casa (IP → hostname → nome). 401 chave inválida;
  503 `{install:false, reason}` com o recurso desligado ou o MeshCentral fora.
- `POST /api/remote/agent` — mesmo header e corpo do enroll; revalida o cadastro e devolve o instalador do agente Windows
  (`application/octet-stream`, `AtivosTI-AcessoRemoto.exe`, já com o grupo da empresa), buscado no MeshCentral interno.
  O PC baixa por aqui porque não confia no certificado próprio do MeshCentral. 403 `EnrollResult` se não cadastrado; 401; 503.
Admin:
- `GET /api/remote` → `{ enabled; problem: string|null; configured; keyPrefix; keyCreatedAt; serverUrl; meshUrl; installed; online;
  computers /* Desktop+Notebook+Server */; unlinked; settings: { promptUser; allowFiles } | null }` (com `enabled:false` o resto vem vazio)
- Com o recurso desligado as rotas abaixo respondem 404 "Acesso remoto não configurado neste servidor."
- `POST /api/remote/key` → `{ key }` (`atr_` + 48 hex; mostrada uma vez) — legado; a tela usa `/api/pcs/key`
- `PUT /api/remote/settings` `{ promptUser, allowFiles }` → `{ warning: string|null }` (salva mesmo com o MeshCentral fora; a
  faixa vermelha é sempre ligada e não tem campo)
- `POST /api/remote/devices/{id}/session` → `{ url }` (abrir em nova aba; login de uso único válido por 60 s). 409 `{error}`:
  "Agente remoto não instalado neste equipamento." / "Computador desligado ou sem rede no momento."; 503 MeshCentral fora;
  403 para quem não é Admin. Cada chamada grava uma linha no histórico.
- `GET /api/remote/sessions?take=100` → `{ id; startedAt; endedAt; userName; deviceName; deviceId; pcUser; result }[]`,
  `result` = `Requested | Active | Accepted | Refused /* recusado ou não iniciado em 2 min */ | Ended | Failed`
- `GET /api/remote/unlinked` → `{ id; hostname; ips; online; loggedUser; lastSeenAt }[]` (agente instalado, sem equipamento)

## Operadoras (Configurações → Operadoras) — Admin
- `GET /api/providers` → `ProviderDto[]` (por nome)
- `POST /api/providers` `ProviderInput` → `ProviderDto`; `PUT /api/providers/{id}` `ProviderInput` → `ProviderDto` | `400 {error}` | `404`
- `DELETE /api/providers/{id}` → `204` | `404` — os links dela ficam "sem operadora"; incidentes antigos não mudam.
  Nome repetido (inclusive dois pedidos ao mesmo tempo) → `400 {error: "Já existe uma operadora com esse nome"}`. Editar sem mudar
  o nome não verifica repetição (nomes quase iguais vindos da migração, como "Telefônica" e "Telefonica", continuam editáveis).
```ts
ProviderDto { id; name; supportPhone: string|null; supportEmail: string|null; contractNumber: string|null;
  contractRepairHours: number|null; notes: string|null; linkCount: number /* links que usam a operadora */ }
ProviderInput { name /* 1–60, sem repetir (ignora maiúsculas/acentos) */; supportPhone? /* até 40 */; supportEmail? /* até 120 */;
  contractNumber? /* até 60 */; contractRepairHours?: number|null /* 0,25–720 h: prazo de reparo do contrato */; notes? /* até 500 */ }
```
Erros: "Informe um nome", "Use no máximo 60 caracteres", "Já existe uma operadora com esse nome", "E-mail do suporte inválido",
"Prazo do contrato entre 0,25 e 720 horas" etc.

## Usuários (Configurações → Usuários) — Admin
- `GET /api/users` → `{ id; name; email; role; source: "Local"|"Directory"; username: string|null; active; lastLoginAt; mustChangePassword; isMe }[]`
- `POST /api/users` `{name, email, role, password}` → usuário local (troca a senha no 1º acesso) | `400 {error}`
- `PUT /api/users/{id}` `{name, role, active}` → usuário | `400 {error}` (não pode tirar o próprio admin; manter ≥ 1 admin ativo e ≥ 1 admin **local** ativo — para entrar se o AD estiver fora; usuários do AD não contam)
- `POST /api/users/{id}/password` `{password}` → `204` (redefine; troca obrigatória no próximo acesso; só usuários locais)
- `DELETE /api/users/{id}` → `204` | `400 {error}` (mesmas regras de admin ativo/admin local)
Usuários do AD aparecem com `source: "Directory"` depois do primeiro login; o perfil deles vem dos grupos do AD.

## Login pelo Active Directory (Configurações → Active Directory) — Admin
- `GET /api/settings/directory` → `{ enabled; host; port; useSsl; domain; netbiosName; baseDn; adminGroup; viewerGroup; effectiveBaseDn; insecure }`
  (padrão sem configuração: LDAPS `port: 636, useSsl: true`; `insecure: true` = sem LDAPS, a tela mostra o aviso de senha sem criptografia;
  o servidor também registra um aviso no log ao salvar sem LDAPS)
- `PUT /api/settings/directory` `{enabled, host, port, useSsl, domain, netbiosName?, baseDn?, adminGroup?, viewerGroup?}` → `204` | `400 {error}`
  (`400` também se o domínio/NetBIOS já estiver num AD ativo de outra empresa do mesmo servidor, ou, no login e no teste,
  se o host do AD for proibido por `Security:AllowPrivateOutbound`; o mesmo vale para o servidor SMTP da tela).
- `POST /api/settings/directory/test` `{ settings: <mesmo corpo do PUT>, username, password }` → `{ ok: boolean; message: string; groups?: string[] }`
Login (`POST /api/auth/login`, campo `email` = "e-mail ou usuário"): usuário local pelo e-mail; senão AD com `EMPRESA\joao`,
`joao@empresa.local` ou `joao`. Grupo de administradores → Admin; grupo de visualização (ou qualquer usuário, se vazio) → Viewer;
fora dos grupos → `403 {error}`. AD fora do ar → `503 {error}`. Usuário desativado → `403 {error}`.
`POST /api/auth/password` responde `400` para usuários do AD (a senha é a da rede).

## Logotipo e nome da empresa
- `POST /api/settings/logo` (multipart, campo `file`: PNG, JPG ou WebP, até 512 KB) → `{ logoVersion }` | `400 {error}`; `DELETE /api/settings/logo` → `204`
- `GET /api/branding` (público) → `{ name: string|null; logoVersion: number|null; hideSourceLink: boolean }` (`hideSourceLink` = true só na instalação do IIS: a interface esconde o link "código-fonte") (sem login: só quando há uma única empresa)
- `GET /api/branding/logo` → a imagem (404 se não houver). Use `?v=<logoVersion>` na URL para atualizar o cache.
- Nome: `PUT /api/settings` `{tenantName}` (já existente).

## Varredura de rede (scan) e atalhos de equipamentos — Admin
- `POST /api/scans` `{siteId, target}` (target: `10.2.1.0/24` até /22, um IP, ou `10.2.1.10-10.2.1.50`) → `ScanView` | `400 {error}`
  ("Nenhum agente online…", faixa inválida/grande demais, "Já há varreduras em andamento")
- `GET /api/scans/{id}` → `ScanView` (consulte a cada 2–3 s até `status` = `Done` ou `Failed`); `GET /api/scans` → últimas 20
```ts
ScanView { id; siteId; target; status: "Pending"|"Running"|"Done"|"Failed"; scanned: number; total: number; error: string|null;
  createdAt; startedAt; finishedAt;
  interceptedPorts: number[] /* portas de telefone (5060/5061) abertas em ≥80% dos IPs encontrados (mín. 5): resposta do firewall (SIP ALG), ignoradas na sugestão */;
  hiddenPhantoms: number /* IPs escondidos: pinged=false e só portas interceptadas abertas (IPs vazios respondidos pelo firewall) */;
  hosts: { ip; hostname: string|null; latencyMs: number|null; openPorts: number[]; snmpSysName: string|null; snmpSysDescr: string|null;
           suggestedCategory: DeviceCategory /* recalculada no servidor (Discovery.Suggest) */; suggestedName: string; existingName: string|null /* já cadastrado na filial */ }[] }
```
  Um único IP serve para **Detectar** o tipo de um equipamento antes de cadastrar.
- `POST /api/devices/bulk` `{siteId, devices: {ip, name, category, groupId?, sector?}[]}` → `{created, skipped}` (IP já cadastrado na filial é pulado)
- `POST /api/devices/type` `{ids: string[] (1–1024), category?: DeviceCategory, groupId?: string}` → `{updated}` — "Mudar tipo" em lote.
  Informe **um** dos dois: `category` troca o tipo e tira do grupo da empresa (porta TCP padrão acompanha o tipo; porta digitada à mão é
  mantida; Notebook → "pode ficar desligado"); `groupId` coloca no grupo e mantém o tipo. Switch que deixa de ser switch é desligado
  como switch de acesso dos outros equipamentos. Ids de outra empresa são ignorados.
- Agente → `POST /api/agent/scans/{id}`: cada host pode trazer `pinged: boolean` (1.1.4+, opcional; agentes antigos não enviam).
- `PATCH /api/devices/{id}/enabled` `{enabled}` → `{id, enabled}` (liga/desliga o monitoramento de um equipamento)

## Servidores (serviços e recursos) — Admin
- `GET /api/servers/config/{deviceId}` → `{ id; name; snmpEnabled; monitorResources; cpuLimit; memoryLimit; diskLimit;
  services: {name, port}[]; common: {name, port}[] /* sugestões: RDP 3389, SMB 445, SQL 1433… */ }`
- `PUT /api/servers/config/{deviceId}` `{services: {name, port}[], monitorResources, cpuLimit, memoryLimit, diskLimit}` → `204` | `400 {error}`
  (até 20 serviços, portas sem repetir; limites 50–100% ou 0 = não avisar; recursos exigem SNMP ativo no equipamento).
Serviço fora com o servidor respondendo → equipamento **Down** ("Serviço SQL Server (porta 1433) não responde").
Recurso acima do limite → **Degraded** ("Disco E: 93% · CPU 95%"). Os dados vêm em `DeviceDetails.services/resources`
(também em `DeviceDto.details`).

## Nobreak e sensor de temperatura — Admin
- `GET /api/devices/{id}/sensor` → `{ id; name; category; snmpEnabled; upsWarnBelowPercent; oid; divisor; warnAbove; criticalAbove }`
- `PUT /api/devices/{id}/sensor` `{upsWarnBelowPercent, oid?, divisor, warnAbove, criticalAbove}` → `204` | `400 {error}`
Nobreak (tipo `Ups`, SNMP ativo): na bateria ou bateria baixa → **Down** ("Nobreak na bateria (queda de energia) · 78% · 23 min");
carga abaixo do mínimo → **Degraded**. Sensor (tipo `TemperatureSensor`, SNMP + OID): ≥ crítico → **Down**, ≥ atenção → **Degraded**.
Leituras em `DeviceDetails.power` (`{onBattery, batteryStatus, chargePercent, minutesRemaining, secondsOnBattery}`) e `DeviceDetails.temperatureC`.
Storage/NAS pode usar o mesmo "Configurar" dos servidores (serviços e disco).

## Velocidade dos links (tráfego)
- `GET /api/devices/{id}/traffic?hours=24` (1–744) → `TrafficDto { deviceId; name; bandwidthMbps: number|null; inMbps: number|null;
  outMbps: number|null /* medição de até 5 min, senão null */; at: string|null /* última medição */; full: boolean;
  points: { at; inMbps; outMbps; inMaxMbps; outMaxMbps }[] /* média e pico, blocos de 5 min (ou maiores: até ~300 pontos) */;
  configured: boolean /* link com porta cadastrada */ }`
- `GET /api/devices/{id}/interfaces` → `{ readAt: string|null; interfaces: NetInterface[] }` — portas lidas por SNMP (para a tela).
- Erros no cadastro: "Porta: no máximo 80 caracteres.", "Equipamento do tráfego não encontrado.", "Ative o SNMP em \"X\" para ler o
  tráfego do link.", "Para ler o tráfego no próprio link, ative o SNMP dele ou escolha o roteador/firewall."

Agente (1.1.18+, campos opcionais — agentes/servidores antigos ignoram):
- `AgentDevice.traffic?: { host; snmp: SnmpSettings; interface }` — só links com porta cadastrada e SNMP no equipamento de origem
  (ativo). O agente lê a cada 60 s `ifHCInOctets/ifHCOutOctets` (64 bits; senão `ifInOctets/ifOutOctets`, 32 bits com volta) e
  `ifHighSpeed`; acha a porta pelo nome como no diagnóstico de porta (cache conferido a cada leitura). Taxa = diferença ÷ tempo
  (`TrafficRules.RateMbps`; contador de 64 bits que volta atrás = reinício, sem taxa; > 400 Gb/s = descartada). Envia
  `DeviceDetails.traffic = { inMbps; outMbps; speedMbps: number|null; interface: string|null; at }` (3 falhas seguidas = some).
- `AgentDevice.listInterfaces?: boolean` — com SNMP e (link, firewall, link/switch ou origem de tráfego de algum link): o agente lê a
  tabela de portas de hora em hora e manda `POST /api/agent/interfaces` `{ devices: { deviceId; interfaces: NetInterface[] }[] }`
  (`NetInterface { index; name; alias: string|null /* ifAlias */; speedMbps: number|null; up: boolean|null }`, até 512).
  Servidor antigo responde 404: o agente ignora.

Servidor: grava a medição em `DeviceStates.Traffic*` (só se mais nova que a gravada e com hora entre −1 h e +5 min), soma em
`LinkTrafficSamples` (blocos de 5 min, média e pico; apagados após 90 dias) e decide o aviso: maior % (download ou upload) da
velocidade contratada ≥ 90% por 10 min seguidos → `NotifyKind.LinkFull`, nível Atenção, "Link quase cheio – {filial} ({operadora})";
abaixo de 75% → `LinkFullOk` "Link normal de novo – …" ("Ficou cheio por …"). Sem velocidade contratada ou em manutenção: não avisa.
Até a 1.1.17 o servidor descartava `services`, `resources`, `power`, `temperatureC` e `system` dos envios do agente (corrigido na 1.1.18).

## Antenas Wi-Fi (ExtremeCloud IQ) — Configurações → Antenas
O **servidor** (não o agente) lê a nuvem ExtremeCloud IQ a cada 5 min (`WifiPoller`; precisa de saída HTTPS para
`api.extremecloudiq.com`). `GET {apiUrl}/devices?page&limit=100&views=FULL` (só APs); se a lista não trouxer `active_clients`,
conta `GET /clients/active` por `device_id`. Cada AP é ligado a um equipamento da empresa por **nº de série**, depois **IP**,
depois **nome** (`WifiRules.MatchKey`: minúsculo, sem domínio, só letras/números), preferindo o tipo `AccessPoint`.
Grava `DeviceStates.WifiClients/WifiAt/WifiConnected` e `WifiClientSamples` (blocos de 5 min: média, pico; 90 dias).
Níveis (`WifiRules.Level`): até `warnAbove` (padrão 20) = `Normal`, até `fullAbove` (padrão 40) = `Busy`, acima = `Full`;
AP desconectado = 0 aparelhos. Leitura com mais de 20 min = sem número.
- `GET|PUT /api/wifi/settings` (admin) → `WifiSettingsDto { enabled; apiUrl; hasToken; lastSyncAt; lastOkAt; lastError: string|null;
  apsFound; apsMatched; unmatched: XiqAp[] }`; entrada `{ enabled; apiUrl?; token?: string|null /* null = mantém, "" = apaga */ }`.
  Chave guardada criptografada (`SecretBox`); `apiUrl` só https.
- `POST /api/wifi/sync` (admin, limite "outbound") → `{ ok; error; apsFound; apsMatched }` — "Ler agora".
- `GET /api/sites/{id}/wifi` → `SiteWifiDto { siteId; siteName; plans: FloorPlanDto[]; aps: WifiApDto[]; clients; integration: boolean }`
  `FloorPlanDto { id; siteId; name; sortOrder; width; height; updatedAt }`
  `WifiApDto { deviceId; name; ip; status; floorPlanId; x; y /* 0–1 na planta */; clients; connected; at; warnAbove; fullAbove; customLimits; level }`
- `GET /api/wifi/overview` → `SiteWifiDto[]` (filiais com antena posicionada; visão "Wi-Fi" da TV).
- `GET /api/sites/{id}/wifi/history?hours=24` → `{ hours: string[]; aps: { [deviceId]: (number|null)[] } }` (média por hora).
- `GET /api/floorplans/{id}/image` → imagem (PNG/JPEG/WebP conferidos pelos bytes; cache privado de 1 dia).
- Admin: `POST /api/sites/{id}/floorplans` (multipart `file` + `name`; até 10 MB, até 10000 px, até 20 plantas por filial; PDF é
  convertido em imagem no navegador, uma planta por página), `PUT /api/floorplans/{id}/image` (troca a imagem, mantém as antenas),
  `PUT /api/floorplans/{id}` `{ name?; sortOrder? }`, `DELETE /api/floorplans/{id}` (tira as antenas da planta),
  `PUT /api/floorplans/{id}/aps` `[{ deviceId; x: number|null; y: number|null }]` (equipamento da mesma filial; null = tira da planta),
  `PUT /api/devices/{id}/wifi-limits` `{ warnAbove: number|null; fullAbove: number|null }` (null = padrão; 1–500, atenção < cheia).
- `GET /api/reports/wifi?from&to&siteId?&planId?&site?` (admin, aba Relatórios → Wi-Fi) → `{ peak: WifiPeakHours; aps: WifiApReportRow[];
  timeZoneId; days }`. `WifiPeakHours { average: (number|null)[7][24] /* média de aparelhos somados, dia da semana × hora local */;
  max: number[7][24]; peakWeekday; peakHour; peakAverage; hourAverage: (number|null)[24]; samples }`
  `WifiApReportRow { deviceId; name; siteName; planName; average; max; peakWeekday; peakHour; peakAverage }`. Fuso = o do SLA.

## Modelo, firmware e reinicialização (SNMP de sistema)
`AgentConfig.systemInfoIntervalSeconds` (opcional; servidor manda `Monitoring:SystemInfoIntervalSeconds`, padrão 3600, mínimo 300).
O agente 1.1.13+ lê, de qualquer equipamento com SNMP ativo e respondendo, nesse intervalo: `sysDescr`, tempo ligado (o maior entre
`sysUpTime`, `hrSystemUptime` e `snmpEngineTime`) e ENTITY-MIB (`entPhysicalModelName`/`entPhysicalSoftwareRev`, primeiro informado).
Envia em `DeviceDetails.system = { description; model; firmware; bootAt }` (`bootAt` = agora − tempo ligado; muda só se mexer mais
de 5 min). Agente antigo ou servidor antigo: campo ausente, nada muda. O servidor grava em `DeviceStates.SysDescription/SysModel/
Firmware/BootAt/SysInfoAt` e mantém a última leitura (equipamento fora ou envios sem `system`); sem `firmware`, tira a versão da
descrição (`FirmwareRules.ExtractVersion`).

## O que monitorar (Configurações)
- `GET /api/groups` →
```ts
{ categories: { category: DeviceCategory; label; defaultLabel; icon; monitored: boolean; deviceCount: number }[];   // na ordem de exibição; label = nome dado pela empresa (ou o padrão)
  custom: { id; name; icon; monitored: boolean; deviceCount: number }[];
  icons: string[] }   // ícones permitidos para grupos da empresa
```
- `PUT /api/groups/categories/{category}` `{monitored}` → `204` (liga/desliga um tipo padrão)
- `PUT /api/groups/categories/{category}/label` `{label}` → `{category, label, defaultLabel}` (renomeia um tipo padrão; vazio ou
  igual ao padrão = volta ao padrão) | `400 {error}` ("Já existe um tipo ou grupo com esse nome", "Use no máximo 40 caracteres").
  O nome novo vale em `GroupDef.label`/`CategoryView.label` do painel e da TV.
- `POST /api/groups` `{name, icon, monitored?}` → grupo criado | `400 {error}` ("Informe um nome", "Já existe um grupo com esse nome")
- `PUT /api/groups/{id}` `{name, icon, monitored}` → grupo; `DELETE /api/groups/{id}` → `204` (equipamentos voltam ao tipo deles)
Desligado = os equipamentos não são verificados pelo agente e não aparecem no painel (continuam cadastrados).

## Avisos (canais)
- `GET /api/channels` → `ChannelDto[]`; `POST`, `PUT /{id}`, `DELETE /{id}`
- `POST /api/channels/{id}/test` → `{ ok: boolean; error: string|null }` (envia uma mensagem de teste, sem filtro de nível)
```ts
ChannelDto { id; type: ChannelType; name; target; enabled; levels: AlertLevel[]; notifyRecovery: boolean; hasSecret: boolean }
ChannelInput { type; name; target; enabled; levels?: AlertLevel[] /* padrão ["Critical"] */; notifyRecovery?: boolean /* padrão true */;
  secret?: string /* Telegram: token do bot; só escrita, vazio mantém o atual */ }
```
- `target`: Email = destinatários separados por vírgula (até 20); Teams = URL do webhook do Workflow; Telegram = chat id
  (ex.: `-1001234567890`) ou `@canal`. Telegram exige `secret` (token do @BotFather, `123456789:ABC…`) ao criar.
- Cada canal recebe só os níveis marcados; "voltou" (normalização) chega se `notifyRecovery` e se o nível do problema estiver marcado.
  Quedas simultâneas continuam agrupadas (20 s) e equipamentos atrás de um link fora não geram aviso próprio.

## Servidor de e-mail (Configurações → E-mail) — Admin
- `GET /api/settings/email` → `{ host; port; user; from; security: "StartTls"|"SslOnConnect"|"None"; insecure; hasPassword; usingServerDefault }`
- `PUT /api/settings/email` `{host, port, user, password?, from, security}` → `204` | `400 {error}` (senha só escrita; host vazio = usar o do appsettings).
  `security`: `StartTls` (587, padrão), `SslOnConnect` (465) ou `None` (sem criptografia, só se escolhido; `insecure: true`).
  Compatibilidade: sem `security`, usa o antigo `useStartTls` (true → StartTls; false → 465 = SslOnConnect, outras portas = StartTls).
  Nunca há modo automático que caia para texto puro.
- `POST /api/settings/email/test` `{to}` → `{ ok; error }` (no máximo 5 por minuto por empresa → `429`)

## Agentes
- `GET /api/agents` → `{ id; name; keyPrefix; lastSeen: string|null; version: string|null; online: boolean;
  outdated: boolean /* versão do agente menor que a do servidor (desconhecida = false) */; latestVersion: string /* versão do servidor */ }[]`
- `POST /api/agents` `{name}` → `{ id; name; key }` (a chave só aparece nesta resposta)
- `DELETE /api/agents/{id}` → `204`

## Geolocalização
- `GET /api/geocode?q=` (endereço ou CEP) → `{ label: string; lat: number; lon: number; city?: string|null; state?: string|null; approximate?: boolean }[]` (`state` = UF de 2 letras; com CEP, cidade/UF vêm do ViaCEP; `approximate` = true quando o OpenStreetMap não achou a rua ou não respondeu e o ponto é o centro da cidade, da tabela embutida de municípios — CEP pelo código IBGE, texto com "Cidade - UF"/"Cidade/UF")
- `GET /api/cep/{cep}` (admin, `8 dígitos`, com ou sem traço/ponto) → `{ cep: "49010-000"; street: string|null; district: string|null; city: string; state: string; ibge: string|null }` | `404 {error}` (não encontrado/CEP inválido) | `502 {error}` (o servidor não alcançou o ViaCEP: a tela consulta o ViaCEP pelo navegador). Busca pelo navegador: CSP `connect-src` libera `nominatim.openstreetmap.org` e `viacep.com.br`; a tela usa o navegador quando o servidor devolve só o centro da cidade (`approximate`) ou nada. Usado no cadastro de filial para preencher Cidade/UF sozinho.

## Importar planilha (Equipamentos → Importar planilha) — Admin
- `GET /api/devices/import/template` → `modelo-importar-equipamentos.xlsx` (abas Equipamentos [só cabeçalho, listas Tipo e
  Sim/Não], Exemplo, Tipos). Colunas: Filial*, Nome*, IP ou endereço*, Tipo*, Setor, Avisar quando cair, Porta TCP, SNMP,
  Comunidade SNMP, Monitorar CPU/memória/disco, Pode ficar desligado. Cabeçalho reconhecido sem acento/maiúsculas, em
  qualquer ordem (regras em `NetMap.Shared.DeviceImportRules`).
- `POST /api/devices/import/preview` (multipart: `file` .xlsx/.csv até 5 MB, `createSites` "true"/"false"; até 2000 linhas) →
```ts
{ rows: { line; site; name; ip; category: DeviceCategory|null; sector: string|null; critical; snmp; monitorResources;
          status: "New"|"NewSite"|"Duplicate"|"Error"; message: string|null }[];
  toCreate: number; newSites: number; duplicates: number; errors: number }
```
- `POST /api/devices/import` (mesmo multipart) → `{ devicesCreated; sitesCreated; skipped }`. Cria só as linhas sem erro;
  ignora mesmo IP na mesma filial (já cadastrado ou repetido). Filial é casada pelo nome (sem acento/maiúsculas).
  400 `{error}` para arquivo ilegível, `.xls`, sem cabeçalho Nome/IP ou vazio.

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
Equipamento importado com `category: "Link"` (sugerida pelo nome/template ou escolhida na tela) entra como link da filial
(`isGateway`), principal e sem operadora — a operadora é escolhida depois no cadastro do equipamento.

## SLA de incidentes (menu SLA)
Desenho: `docs/superpowers/specs/2026-12-03-sla-design.md`. Datas no fuso da empresa; `from`/`to` = `yyyy-MM-dd`, "até" inclusivo,
de ≤ até, início não pode ser no futuro, no máximo 366 dias (senão `400 {error}` em pt-BR).
- `GET /api/sla/report?from=&to=` → `SlaReport` — qualquer usuário logado.
- `GET /api/sla/settings` → `SlaSettingsDto`; `PUT /api/sla/settings` `SlaSettingsDto` → `SlaSettingsDto` | `400 {error}` — Admin.
  `measuredSince` é só leitura (ignorado no PUT). A linha de configuração (e `measuredSince`) nasce na primeira mudança de estado da
  empresa ou no primeiro acesso à tela SLA. Ligar `reportEnabled` pela primeira vez (nunca enviado) marca o mês anterior como já
  enviado: o primeiro e-mail automático é o do mês corrente. O envio automático também pula (sem e-mail) meses que terminaram antes
  de `measuredSince`.
- `POST /api/sla/report/send` `{ from, to }` → `200 {ok: true}` | `200 {ok: false, error}` (erro do SMTP) | `400 {error}` — Admin;
  envia o relatório do período para `reportRecipients` (precisa de Configurações → E-mail); limitado por frequência (mesma regra do "testar e-mail").
O envio automático (dia 1º, mês anterior) não tem rota: roda no servidor.
```ts
SlaReport { tenantName; from; to; measuredSince: string; totals: SlaTotals; byLevel: SlaLevelRow[];
  open: SlaIncidentRow[];        // abertos agora (início antes do fim do período), vencimento mais próximo primeiro
  incidents: SlaIncidentRow[];   // incidentes contados no período, na ordem em que foram decididos
  sites: SlaSiteRow[];           // só filiais com pelo menos um link MONITORADO
  providers: SlaProviderRow[];   // operadoras com link monitorado ou com incidente "Operadora" contado no período
  months: { month: "yyyy-MM"; onTimePercent: number|null }[];   // até 6 meses, só desde o início da medição
  unmonitoredHours: number;      // horas sem monitoramento (agente parado) no período
  targets: { criticalMinutes; highMinutes; warningMinutes; businessHoursOnly: boolean; businessStart: "HH:mm"; businessEnd: "HH:mm";
    businessDays: number[] /* 0 = domingo */; timeZoneId: string; availabilityTargetPercent: number;
    onTimeTargetPercent: number /* meta de % no prazo, padrão 90 */ } }  // metas atuais
SlaTotals { onTimePercent: number|null; tiPercent: number|null; operadoraPercent: number|null;   // null = nenhum incidente contado → "—"; 1 casa, arredondado para baixo (2 de 3 = 66,6)
  onTime: number; late: number; openCount: number; openLate: number;
  avgResolutionMinutes: number|null;     // média do tempo de relógio dos resolvidos contados; null → "—"
  availabilityPercent: number|null }     // 2 casas, para baixo; conta só a partir da 1ª evidência de monitoramento (estado/queda gravados mais antigos);
                                         // null = nada medível (nenhum agente visto, período sem monitoramento ou antes do monitoramento, sem filiais com link, futuro) → "—"
SlaLevelRow { level: SlaLevel; targetMinutes: number; onTime: number; late: number }
SlaIncidentRow { id: number; siteName; deviceName; level: SlaLevel; cause: SlaCause; startedAt: string; endedAt: string|null;
  outcome: SlaOutcome; countedMinutes: number;      // tempo contado (sem pausas por monitoramento parado / fora do horário comercial)
  remainingMinutes: number|null; dueAt: string|null /* calculado na leitura */;
  lateMinutes?: number|null;    // fora do prazo: minutos de relógio além do vencimento (fim − vencimento; aberto: agora − vencimento)
  targetMinutes?: number|null;  // só abertos: prazo efetivo em minutos contados (início → vencimento, já com escalada/horário/pausas) =
                                // uma volta do relógio do prazo; null nos encerrados
  provider?: string|null; circuitId?: string|null; linkRole?: LinkRole|null } // só incidentes de link: operadora/circuito/papel
                                // gravados na abertura (operadora excluída depois = null)
SlaSiteRow { siteId; siteName;
  provider: string|null;          // operadoras dos links da filial, juntas com " + " (ex.: "Vivo + Claro"); null = nenhuma
  availabilityPercent: number|null; // tempo com pelo menos um link monitorado no ar (filial fora = todos fora ao mesmo tempo)
  targetPercent: number;
  downMinutes: number; allowedMinutes: number }   // allowedMinutes = queda permitida no período inteiro; restante = allowed − down
SlaProviderRow { provider /* nome */; providerId: string|null /* null = texto antigo da filial, sem cadastro */;
  sites: number; links: number;   // filiais e links monitorados dessa operadora
  availabilityPercent: number|null; // por link: soma do tempo fora de cada link ÷ (período × links)
  outages: number; avgRepairMinutes: number|null;
  late: number;                   // incidentes "Operadora" fora do prazo: com contractRepairHours, o prazo do CONTRATO
                                  // (tempo corrido) substitui o prazo do SLA; sem ele, vale o prazo do SLA do nível
  supportPhone: string|null; supportEmail: string|null; contractNumber: string|null; contractRepairHours: number|null }
SlaSettingsDto { criticalMinutes; highMinutes; warningMinutes: number /* 1–43200 */; businessHoursOnly: boolean;
  businessStart: "HH:mm"; businessEnd: "HH:mm"; businessDays: number[] /* 0 = domingo; ≥ 1 dia */; timeZoneId: string;
  availabilityTargetPercent: number /* 90–100 */; reportEnabled: boolean; reportRecipients: string|null /* até 20 e-mails */;
  showOnTv: boolean; measuredSince?: string;
  onTimeTargetPercent?: number|null /* 50–100, padrão 90; ausente/null no PUT = mantém o valor gravado */ }
SlaLevel = "Critical" | "High" | "Warning"            // Crítico | Alto | Atenção
SlaCause = "Ti" | "Operadora"
SlaOutcome = "OpenOnTime" | "OpenLate" | "OnTime" | "Late"
```
Campos `null` aparecem como "—" na tela e no e-mail (nunca como 0% ou 100%). Mudar as metas não altera incidentes já abertos ou
encerrados (cada um guarda o prazo da abertura). O relatório usa o estado gravado de cada incidente: equipamento excluído, desativado
ou fora de "O que monitorar" tem o incidente aberto **cancelado e gravado** na hora (telas de cadastro) e pelo vigia a cada 15 s;
cancelado que já tinha vencido conta como fora do prazo no período do vencimento; cancelado ainda no prazo não conta. A primeira
leitura de um equipamento (estado ainda desconhecido) nunca abre incidente; incidente aberto pela volta do link que volta em até
2 min vira absorvido.

## Histórico
- `GET /api/outages?days=30` →
```ts
{ items: { id; siteName; deviceName; ip; category; status; reason; startedAt; endedAt: string|null; durationSeconds: number }[];
  availability: { siteId; siteName; percent: number }[] }
// availability: só filiais com link MONITORADO. % = tempo em que pelo menos um link monitorado estava no ar (filial fora =
// todos os links fora ao mesmo tempo), cada link contando desde que virou link (a filial, desde o link mais antigo).
// Não desconta períodos sem monitoramento (o relatório de SLA desconta).
```

## Configurações
- `GET /api/settings` → `{ tenantName; tvUrl }`
- `PUT /api/settings` `{ tenantName }` → `204`
- `POST /api/settings/tv-token` → `{ tvUrl }` (gera nova chave, invalidando o link antigo)

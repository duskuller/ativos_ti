# CLAUDE.md — guide for the AI maintainer of Ativos TI

Ativos TI is a real-time network monitoring product (map + category boards on an IT wall TV, e-mail/Teams
alerts). The owner is a non-programmer IT person who asks for changes in Portuguese; **you** maintain the
code. Phase 1 runs on a company Windows Server (IIS); later the same product goes to a VPS as multi-tenant SaaS.

Naming: the product is called **Ativos TI** everywhere the user sees it (UI, e-mails, Teams, docs, Windows service
`AtivosTIAgent`, IIS site/pool `AtivosTI`, `C:\AtivosTI`, zips `AtivosTI-*.zip`, assemblies `AtivosTI.Server.dll` /
`AtivosTI.Agent.exe`). Code projects/namespaces keep the internal name `NetMap.*` — don't rename them.

Always reply to the user in **Portuguese (pt-BR)**, in simple terms. Code identifiers/comments may be English
or Portuguese (existing code uses Portuguese comments — follow the file you are editing).

## Source of truth (read before changing behavior)

- `docs/PENDENTES.md` — what the owner asked to keep for later (unreleased changes, next version). Read it at the start; update it when you release or when the owner asks you to "guardar na memória".

- `docs/superpowers/specs/2026-11-30-netmap-monitoramento-design.md` — design: goals, non-goals, statuses,
  thresholds (5 s checks, 3 fails = Down, 2 OK = Up, agent offline after 90 s, 20 s alert grouping...).
- `docs/api-contract.md` — REST/SignalR contract between server and web (and enums).
- **When behavior changes, update these docs in the same change.** Also update `docs/instalacao/*` (pt-BR,
  end-user) when anything the installer/user sees changes (config keys, menus, ports, scripts).

## Project map

| Path | What it is |
|---|---|
| `src/NetMap.Shared/` | Agent↔server protocol DTOs (`Protocol.cs`), enums (`Enums.cs`), pure rules (`StatusRules.cs`: hysteresis, site status, printer error decoding; `SlaRules.cs`: SLA levels, deadlines, business-hours counting, on-time %, availability), `JsonDefaults` (camelCase + string enums). |
| `src/NetMap.Server/` | ASP.NET Core (.NET 10). `Program.cs` (DI, auth cookie, SignalR, `/healthz`, SPA fallback), `Data/` (EF Core `AppDb`, entities, `Migrations/`), `Endpoints/` (`AuthEndpoints`, `AgentEndpoints` = `/api/agent/*`, `ManagementEndpoints` = CRUD/dashboard/zabbix/geocode/settings + operadoras `/api/providers` (entity `LinkProvider`, UI Configurações → Operadoras), `SlaEndpoints` = `/api/sla/*`, `InventoryEndpoints` = coletor de atualizações `/api/inventory/*` + `/api/collector`, `PcEndpoints` = `/api/pcs` (Configurações → Computadores (GPO): one `atp_` key via `Services/PcKeys.cs`, same hash in `CollectorKeyHash` and `RemoteKeyHash`), `DeviceImportEndpoints` = `/api/devices/import/*` (Importar planilha: modelo .xlsx + prévia + importação; file read/write without libraries in `Services/Spreadsheet.cs`, rules `NetMap.Shared.DeviceImportRules`, service `Services/DeviceImport.cs`, UI `web/src/pages/SpreadsheetImportPage.tsx`), `TrafficEndpoints` = `/api/devices/{id}/traffic|interfaces` (velocidade dos links: `Services/LinkTraffic.cs` `LinkTrafficRecorder` grava `DeviceStates.Traffic*` + `LinkTrafficSamples` 5 min/90 dias e decide o aviso `NotifyKind.LinkFull|LinkFullOk`; rules `NetMap.Shared.TrafficRules`; agent `Snmp/TrafficProbe.cs` + `InterfaceLister`, route `POST /api/agent/interfaces`; UI `LinkTrafficFields`/`LinkTrafficChart`), `WifiEndpoints` = `/api/wifi/*` + `/api/floorplans/*` + `/api/sites/{id}/wifi` + `/api/reports/wifi` (Antenas Wi-Fi: o **servidor** lê o ExtremeCloud IQ a cada 5 min em `Services/Wifi.cs` (`XiqClient`, `WifiSync` liga AP→equipamento por série/IP/nome, `WifiPoller`), grava `DeviceStates.Wifi*` + `WifiClientSamples` 5 min/90 dias; plantas `FloorPlan` (imagem no banco, PDF convertido no navegador com pdfjs); rules `NetMap.Shared.WifiRules`; demo `Services/DemoWifi.cs` + `Resources/demo/planta-*.png`; UI `web/src/components/wifi/*`, `pages/WifiSettingsPage.tsx`, TV `visao=wifi`), `MaintenanceEndpoints` = `/api/maintenance` + `/api/warranties` + `/api/licenses` (menus Manutenções e Garantias e licenças; `Services/Maintenance.cs`: `MaintenanceScope` = active windows used by Ingestion/SlaTracker/Dashboard to suppress alerts/SLA, `MaintenanceCloser`/`MaintenanceWatcher` = after a window ends, still-down devices alert + open SLA; `Services/ExpiryWatcher.cs` = warranty/license alerts 60/30/7/0 days, `NotifyKind.Expiring`; rules `NetMap.Shared.MaintenanceRules`/`ExpiryRules`), `ReportEndpoints` = `/api/reports/*` + `/api/firmware` (menu Relatórios, admin; tab Rede = SNMP model/firmware/boot from `DeviceStates.Sys*` vs `FirmwareBaseline`, rules `NetMap.Shared.FirmwareRules`, agent `Snmp/SystemInfoProbe.cs`; built by `Services/Reports.cs` `ReportBuilder`, pure rules `NetMap.Shared.ReportRules`; UI `web/src/pages/ReportsPage.tsx`)), `Services/` (Dashboard, Ingestion, SiteLinks (a site's links = devices with `IsLink`, Principal/Backup, combined link status — use it; `Site.GatewayDeviceId`/`Site.LinkProvider` are legacy, read-only fallback), Realtime/StatusHub, Notifications e-mail+Teams, AgentWatchdog, MonitoringGapRecorder (periods without agent), SlaTracker (opens/escalates/closes incidents inside ingestion), SlaReport/SlaReportEmail (report + monthly e-mail HTML), SlaMonthlyReporter, Zabbix, Geocoder, Seeder + DemoSimulator, Tenancy, InventoryService (PC inventory from the update collector: ingest, classify via `NetMap.Shared.InventoryRules`, link to device by IP/hostname/name; collector 1.2.0+ also sends disks/security/hardware — rules in `NetMap.Shared.MachineHealth`, "Disco quase cheio" alert 90% in / 85% out via `NotifyKind.DiskFull|DiskOk`), `Remote/` = acesso remoto via MeshCentral (`MeshControlClient` control websocket, `MeshCookie` AES-256-GCM login cookies, `RemoteService` enroll/session/sync, `RemoteStatusPoller` 30 s; endpoints `RemoteEndpoints` = `/api/remote/*`; UI Configurações → Acesso remoto + column in Equipamentos)). Serves the built SPA from `wwwroot/`. |
| `src/NetMap.Agent/` | Worker Service, runs as Windows Service "Ativos TI - Agente". Downloads config every 30 s (`GET /api/agent/config`), checks devices (ICMP/TCP, SNMP printers/links/switch ports), keeps hysteresis, posts changes + 30 s full snapshot (`POST /api/agent/report`, header `X-Agent-Key`). Options: `AgentOptions.cs` (section `Agent`). |
| `web/` | React 18 + TypeScript + Vite, react-leaflet (OpenStreetMap tiles, `web/src/components/map/tiles.ts`; CSP img-src in `Security.cs`), `@microsoft/signalr`. `npm run build` writes into `src/NetMap.Server/wwwroot` (see `vite.config.ts`). UI text in pt-BR. |
| `tests/NetMap.Tests/` | xUnit tests (shared rules, agent logic with fakes, server logic). |
| `deploy/` | `publish.ps1`/`publish.sh` (build zips into `out/`), `iis/install-iis.ps1`, `agent/install-agent.ps1` + `uninstall-agent.ps1`, `postgres/` (Windows DB setup + `backup-database.ps1` [-Schedule: daily task, `C:\AtivosTI\backups`, 14 days] / `restore-database.ps1`), `coletor/` (`coletor-atualizacoes.ps1` + `install-coletor.ps1`/`uninstall-coletor.ps1`: PowerShell 5.1 scheduled task on each Windows PC, SYSTEM, sends OS/Windows Update/Office/winget data with header `X-Collector-Key`; copied into the agent zip folder `coletor/`; the collector script must keep its UTF-8 BOM, installers ASCII-only), `docker/` (`server.Dockerfile`, `agent.Dockerfile`, `docker-compose.yml` with Postgres + Caddy HTTPS, `docker-compose.agent.yml`, `.env.example`), `remoto/` (`install-meshcentral.ps1`/`uninstall-meshcentral.ps1` on the IIS server: Node.js + MeshCentral pinned versions, port 4430, AES-256-only TLS, writes `Remote:*`; server name must contain a dot or MeshCentral runs LAN-only; `install-remoto.ps1`/`uninstall-remoto.ps1` on PCs via GPO, header `X-Remote-Key`, installs only if the PC is registered; server zip gets the first pair, agent zip the second; ASCII-only), `computadores/` (`instalar-pc.ps1`/`desinstalar-pc.ps1`: single GPO script per PC that runs the collector and remote installers with one `atp_` key; agent zip folder `computadores/` also carries copies of the collector + remote PC scripts; ASCII-only), `vps/` (`install-vps.sh`, `update.sh`, `backup.sh`, `restore.sh`). Overview: `deploy/README.md`. |
| `docs/instalacao/` | End-user install/operation guides, pt-BR, numbered 01–15 (+ `02b` VPS). `docs/apresentacao/`: PDF and video of the system; `docs/manual/Ativos-TI-manual.pdf`: user manual (pt-BR, demo screenshots only; regenerate it with new screens when features change). |

## Build, test, run (Linux dev container)

```bash
service postgresql start                       # PostgreSQL 16 is installed in the container
# DB/user netmap/netmap (create once if missing):
sudo -u postgres psql -c "CREATE USER netmap WITH PASSWORD 'netmap';" -c "CREATE DATABASE netmap OWNER netmap;"

dotnet build NetMap.slnx
dotnet test                                    # all tests must pass before you finish
cd web && npm ci && npm run build              # type-check + build SPA into wwwroot
dotnet run --project src/NetMap.Server --urls http://localhost:5080   # Development: demo mode on
cd web && npm run dev                          # http://localhost:5173, proxies /api and /hubs to :5080
```

- Dev login: `admin@ativosti.local` / `admin123` (`appsettings.Development.json`). If `Admin:Password` is
  missing, the Seeder generates one and logs it.
- `GET /healthz` → 200 `{status:"ok"}`; install scripts and docs rely on it.
- Migrations are applied automatically at startup. To add one:
  `dotnet ef migrations add <Nome> --project src/NetMap.Server --output-dir Data/Migrations`
  (install the tool with `dotnet tool install -g dotnet-ef` if needed). Never edit an applied migration.
  Field upgrades skip versions (owner went 1.1.2 → 1.1.7) and a real install hit a half-applied state (column existed,
  migration not recorded → 500.30). For new migrations that only add things, write `Up` as idempotent SQL
  (`ADD COLUMN IF NOT EXISTS`, `CREATE TABLE/INDEX IF NOT EXISTS`; see `20261210190127_AcessoRemoto`) and keep
  `MigrationUpgradeTests` passing.
- Run the agent locally: set `Agent:ServerUrl`/`Agent:Key` (env `Agent__ServerUrl`, `Agent__Key`) and
  `dotnet run --project src/NetMap.Agent`.

## Configuration contract (keep in sync with deploy scripts and docs)

Server (`appsettings*.json` or env vars with `__`):
`ConnectionStrings:Default`, `Admin:Email|Password|TenantName` (seed only when no users exist), `Admin:RequirePasswordChange`
(default true: first admin must change the initial password at first login; false in Development),
`App:PublicUrl` (TV link), `Smtp:Host|Port|User|Password|From|Security` (`StartTls`|`SslOnConnect`|`None`; empty = from legacy `UseStartTls` + port, never auto/plaintext), `Demo:Enabled`,
`Monitoring:*` (intervals/thresholds sent to agents; `SystemInfoIntervalSeconds` 3600 = SNMP model/firmware/uptime read, min 300), `Notifications:GroupingSeconds`,
`Security:AllowPrivateOutbound` (true on-prem; false for VPS/SaaS — blocks SSRF to private IPs), `Security:TeamsAllowedHosts`,
`Security:TrustedProxies` (reverse proxy IPs/CIDRs; IIS in-process needs nothing), `Security:Hsts`, `Security:ContentSecurityPolicy`,
`Remote:Enabled|PublicUrl|InternalUrl|LoginKeyHex|ServiceUser|TrustAnyCertificate` (remote access; written by `deploy/remoto/install-meshcentral.ps1`, which `install-iis.ps1 -AcessoRemoto [-NomeAcessoRemoto]` runs for you and then re-runs on every update once `C:\AtivosTI\remoto` exists; preserved by install-iis; off/404 unless all valid),
`Security:KeyProtectionCertificateThumbprint` (Windows LocalMachine\My) or `Security:KeyProtectionCertificatePath|Password` (PFX, Linux/Docker):
optional certificate that encrypts the DataProtection keys stored in the DB (without it, a DB backup alone opens SMTP password/Telegram tokens).
Agent (section `Agent`; the installed values live in `appsettings.Production.json`, written by install-agent and never shipped in the zip — the zip's `appsettings.json` has empty ServerUrl/Key and is replaced on every update; ≤1.1.15 kept them in `appsettings.json`, install-agent migrates; agent logs an Error at start if ServerUrl/Key are empty/example): `ServerUrl`, `Key`, `MaxParallelChecks` (128), `IgnoreTlsErrors`,
`PingTimeoutMs` (2000), `PingAttempts` (2), `PingRetryAfterMs` (1000), `TcpTimeoutMs` (1500), `TcpRefusedMeansUp` (true),
`SnmpTimeoutMs`, `SnmpRetries`, `SnmpMaxRepetitions` (see `AgentOptions.cs`).

If you rename/add a key: update `deploy/iis/install-iis.ps1` (writes `appsettings.Production.json`),
`deploy/agent/install-agent.ps1`, `deploy/docker/docker-compose.yml` + `.env.example`, `deploy/vps/install-vps.sh`
(writes `deploy/docker/.env`; on re-run it keeps `.env` and only appends missing keys), and the pt-BR docs.
SMTP is normally configured in the UI (Configurações → E-mail, stored per tenant, password via `SecretBox`); the
`Smtp:*` keys are only the fallback when the UI is empty, so install-iis no longer writes them.
VPS `.env` keys: `DOMAIN`, `ACME_EMAIL` (Let's Encrypt; empty = `ADMIN_EMAIL`), `DB_PASSWORD`, `ADMIN_EMAIL|PASSWORD`,
`TENANT_NAME`, `SMTP_*` (incl. `SMTP_SECURITY`), `KEY_CERT_PATH|KEY_CERT_PASSWORD` (optional PFX in `deploy/docker/keys/`, mounted read-only), `ALLOW_PRIVATE_OUTBOUND` (false), `DEMO_ENABLED` (false), `SERVER_LOCAL_PORT` (8080, bound to
127.0.0.1 only, used by the scripts for `/healthz`), `AGENT_KEY`. The server image needs `libldap` for AD login on Linux.

## Conventions

- **UI text in pt-BR** (labels, messages, alerts, e-mails, Teams cards). Status/enum values stay English in JSON.
- **JSON**: camelCase, enums as strings — always via `NetMap.Shared.JsonDefaults` (HTTP, SignalR, agent client).
- **Multi-tenant**: every tenant-owned entity has `TenantId`; `AppDb` applies EF global query filters using
  `ITenantContext` (from the login cookie claim or the agent key). New entities must get `TenantId` + a filter.
  Never bypass filters in request handlers. `IgnoreQueryFilters()` is only acceptable where the tenant is not yet
  known (login lookup by e-mail, agent lookup by key hash) and must immediately scope by the found tenant.
  Background services (TenantId = null ⇒ no filter) must group/scope by tenant explicitly.
- Status model: `Up | Degraded | Down | Unreachable | Unknown`; site `Ok | Warning | LinkDown`. Pure rules live in
  `StatusRules` (Shared) and are unit-tested — put new rules there, with tests.
- Keep it simple: one backend language (C#), no new infrastructure (queues, Redis) without a real need.
- Secrets: agent keys are stored hashed; TV access via `Tenant.TvToken` (`/api/tv/enter?k=`); TV cookies carry a token
  fingerprint, so rotating the link logs out old TVs (`Services/Security.cs` → `SessionValidation`).
- Security middleware in `Services/Security.cs`: `SameOriginGuard` (CSRF: mutating /api and /hubs must be same-origin),
  `OutboundGuard` (SSRF), security headers/CSP. Isolation tests: `tests/NetMap.Tests/Server/TenantIsolationTests.cs`.
- Device addresses are validated with `NetMap.Shared.HostValidation` (server and import).

## Deploy flow

1. Build machine: `deploy/publish.ps1` (or `publish.sh`) → `out/AtivosTI-Servidor.zip`, `out/AtivosTI-Agente.zip`
   (agent = win-x64 self-contained single file). Install scripts are copied into the zips.
2. Windows Server: PostgreSQL (`deploy/postgres`), then `install-iis.ps1` (IIS features incl. WebSockets,
   checks ASP.NET Core 10 Hosting Bundle, app pool "AtivosTI" No Managed Code/AlwaysRunning/idle 0, site, ACLs,
   `appsettings.Production.json`, firewall, `/healthz` test). Re-running = update (uses `app_offline.htm`, keeps config).
   Secrets: prompted (hidden) or env `ATIVOSTI_DB_PASSWORD`/`ATIVOSTI_ADMIN_PASSWORD` — don't document passing them as
   arguments. `-CertificateThumbprint` = HTTPS binding; `-KeyCertificateThumbprint` = DataProtection key certificate (grants the pool read on the key).
3. Agent: `install-agent.ps1 -ServerUrl ... -Key ...` → service `AtivosTIAgent` (display "Ativos TI - Agente"),
   auto start, restart on failure. Re-run without params to update. `http://` to another host = warning (script and agent log): prefer HTTPS.
4. VPS/SaaS: `deploy/vps/install-vps.sh` (Ubuntu 22.04/24.04, root; one command: Docker from the official apt repo,
   ufw 80/443, clone/pull `duskuller/ativos_ti` branch `ativos-ti` into `/opt/ativosti` — private repo: `--ask-token` (hidden prompt) or env `ATIVOSTI_GIT_TOKEN` (`--token` still works, discouraged),
   stored in `/root/.config/ativosti/git-credentials` —, writes `deploy/docker/.env` chmod 600, `docker compose up -d
   --build`, waits for `/healthz`, installs `/etc/cron.d/ativosti-backup`). Idempotent: re-run = update.
   `deploy/vps/update.sh` (backup + re-run installer), `backup.sh` (pg_dump → `/var/backups/ativosti`, 14 days),
   `restore.sh`. Compose: `deploy/docker` (Postgres + server + Caddy HTTPS for `DOMAIN`);
   `docker-compose.agent.yml` = agent container for a Linux box inside the company network. A VPS cannot reach
   company devices: an agent must run inside each company network pointing to `https://DOMAIN`.
   Summary of both paths: `deploy/README.md`; user guides `docs/instalacao/02-*` (IIS) and `02b-*` (VPS).
   If you add a project/`Directory.Build.props`/`global.json` that the server or agent build needs, update the
   `COPY` lines in `deploy/docker/*.Dockerfile`.

## Do NOT

- **Do not put background monitoring (pinging devices) inside the IIS app.** IIS recycles/stops it; that is why
  the agent is a separate Windows Service. Server background services are fine only for server concerns
  (alert dispatch, agent watchdog, demo simulator).
- **Do not break the agent protocol** (`NetMap.Shared/Protocol.cs`, `/api/agent/*`) without versioning: agents in the
  field update later than the server. Only add optional fields; for breaking changes add a new route/version and
  keep the old one working. The agent sends `AgentVersion` in each report.
- **Do not show a misleading green**: if the agent is offline, the dashboard must say so ("Monitoramento parado").
- **Do not create alert floods**: keep grouping (20 s) and "Unreachable doesn't alert".
- **Do not commit secrets** (`appsettings.Production.json`, `.env`, real SMTP passwords, Zabbix tokens, agent keys).
- **Never put real company data in the repository** (owner's rule; the repo is public): no real company/domain names,
  server/PC names, IPs, usernames, e-mails or screenshots from the owner's installs — in code, tests, docs, README images,
  PDF/video or commit messages. Use fictitious data ("EMPRESA\usuario", "PC-TI-01", `ativosti.exemplo.com.br`,
  `10.x` demo IPs). Screenshots/media come only from the dev demo database; check them before committing.
- Commits: author `duskuller <duskuller@users.noreply.github.com>` (owner's choice, so they count on the owner's profile),
  keeping the Co-Authored-By trailer for Claude.
- **Licenciamento (discreto):** há uma trava simples que só age quando hospedado no **IIS** (`Services/Licensing.cs` + middleware em `Program.cs`): sem `licenca.key` válido na pasta do servidor, serve a página `Resources/atualizacao.html` ("Sistema em atualização") e bloqueia API/agentes; `/healthz` segue 200. Fora do IIS (VPS/Docker/dev) nunca age. A **chave pública** do dono fica embutida; a **ferramenta geradora** e a **chave privada** ficam **fora do repositório** (entregues ao dono). Não remova a trava, não documente nos guias públicos e nunca commite `licenca.key`/`chave-privada.bin` (já no `.gitignore`).
- Do not enable `Demo:Enabled` outside Development/demos.
- Do not use the retired Teams "Incoming Webhook" connectors — Teams goes through Workflows webhooks.
- Git: the user asked for the project on GitHub, branch `ativos-ti` of `duskuller/ativos_ti`; commit/push there.
- The repository is **public** and licensed **AGPL-3.0** (`LICENSE`); keep the "código-fonte" link (login page + sidebar) pointing to the repository — AGPL section 13 — except on the owner's IIS install, where the owner asked to hide it (`/api/branding` → `hideSourceLink` = `LicenseState.Enforced`). Releases (`vX.Y.Z`) carry the zips from `deploy/publish.sh`; bump `<Version>` in the Server and Agent `.csproj` for each release and add `.github/release-notes/X.Y.Z.md` (pt-BR) — pushing a new `<Version>` to `ativos-ti` makes `.github/workflows/release.yml` run the tests, build the zips and publish `vX.Y.Z` automatically (this cloud session cannot create releases/tags itself). Never commit third-party media (music) or real customer data.

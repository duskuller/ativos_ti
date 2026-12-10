# Acesso remoto (MeshCentral) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Botão **Conectar** em Equipamentos que abre a tela do PC no navegador via MeshCentral, com agente instalado por GPO só em PCs cadastrados, regras de consentimento/faixa e histórico.

**Architecture:** MeshCentral 1.3.2 roda como serviço Windows separado (porta 4430). O Ativos TI fala com ele pelo WebSocket `/control.ashx` autenticado com cookie AES-256-GCM que ele mesmo gera (chave `loginCookieEncryptionKey` compartilhada), cria um grupo por tenant e um usuário espelho por admin, sincroniza estado a cada 30 s e gera URLs de login de uso único para a sessão.

**Tech Stack:** .NET 10 (System.Net.WebSockets, AesGcm), EF Core/Npgsql, React 18, PowerShell 5.1, MeshCentral 1.3.2 (Node.js LTS).

**Spec:** `docs/superpowers/specs/2026-12-10-acesso-remoto-design.md`

## Global Constraints

- MeshCentral fixado em **1.3.2**; nunca commitar arquivos do MeshCentral.
- TLS só AES-256-GCM: `TLS_AES_256_GCM_SHA384:ECDHE-ECDSA-AES256-GCM-SHA384:ECDHE-RSA-AES256-GCM-SHA384`; `webRTC: false`.
- Cookie MeshCentral: JSON + `time` (segundos Unix), AES-256-GCM com os 32 primeiros bytes da chave (chave = 80 bytes hex = 160 chars), saída `iv(12) | tag(16) | cifrado` em base64 com `+`→`@` e `/`→`$`.
- Cookie de sessão do técnico: `{ u, a: 3, once: <guid>, expire: <agora+60 s em ms> }`. Cookie de controle: `{ u: "user//ativosti-svc", a: 3 }` (validade 60 min do lado do MeshCentral; gerar novo a cada conexão).
- Faixa vermelha sempre ligada (sem opção para desligar). Só `UserRole.Admin` conecta.
- Textos de tela em pt-BR; nome visível "Ativos TI - Acesso remoto". Chave do PC: prefixo `atr_` + 48 hex, guardada com `Keys.Hash`.
- Novas entidades com `TenantId` + filtro global. Não quebrar `/api/agent/*`.
- Config do servidor: `Remote:Enabled` (false), `Remote:PublicUrl` (ex. `https://servidor:4430`, usado por navegador e PCs), `Remote:InternalUrl` (padrão `wss://127.0.0.1:4430`; erro de certificado ignorado **só** se o host for loopback), `Remote:LoginKeyHex`, `Remote:ServiceUser` (`ativosti-svc`).

## Review Focus

1. MeshCentral fora do ar/desligado → Equipamentos e o resto do sistema continuam normais; coluna mostra "Acesso remoto indisponível"; Conectar responde 503 com mensagem pt-BR (teste em Task 4 com fake que lança).
2. Dois tenants com PC de mesmo hostname → cada um só vê/conecta o seu nó (grupo por tenant; teste de isolamento Task 4).
3. GPO roda em PC não cadastrado ou com chave errada → instala nada, sai com código 0 e loga motivo (teste de endpoint Task 5: 200 `{install:false}` / 401).
4. Admin clica Conectar duas vezes / URL reaproveitada → segundo uso do mesmo cookie é recusado pelo MeshCentral (`once`); cada clique gera cookie novo e um registro no histórico (teste Task 4).
5. Chave `Remote:LoginKeyHex` ausente/curta → `Remote:Enabled` efetivo = false com aviso no log, sem exceção na inicialização (teste Task 1).

---

### Task 1: Cookie e configuração (regras puras)

**Files:**
- Create: `src/NetMap.Server/Services/Remote/MeshCookie.cs`, `src/NetMap.Server/Services/Remote/RemoteOptions.cs`, `src/NetMap.Server/Services/Remote/MeshRights.cs`
- Test: `tests/NetMap.Tests/Server/RemoteRulesTests.cs`

**Interfaces:**
- Produces: `static string MeshCookie.Encode(IDictionary<string, object?> payload, byte[] key, DateTimeOffset now)`; `static JsonObject? MeshCookie.Decode(string cookie, byte[] key)` (para testes/diagnóstico); `sealed class RemoteOptions { bool Enabled; string? PublicUrl; string InternalUrl; string? LoginKeyHex; string ServiceUser; bool IsUsable(out string? motivo); byte[] Key }`; `static class MeshRights { const long RemoteControl=8, NoTerminal=512, NoFiles=1024, NoAmt=2048, ...; static long ForTechnician(bool allowFiles); static int ConsentFlags(bool promptUser) }` — valores conferidos em `meshuser.js`/`common.js` do pacote 1.3.2 (consent: desktopnotify 1, desktopprompt 8, desktopprivacybar 64; privacybar sempre incluído).

- [ ] Testes: `Encode_RoundTrip_ComChaveDe80Bytes` (Decode devolve `u`, `a`, `time` = now em segundos); `Encode_UsaAlfabetoDoMeshCentral` (sem `+`/`/`); `Encode_ComChaveErrada_DecodeNulo`; `ConsentFlags_FaixaSempreLigada` (`(ConsentFlags(false) & 64) == 64`, `ConsentFlags(true) & 8 == 8`); `ForTechnician_SemArquivos_TemNoFiles`; `Options_ChaveCurta_NaoUtilizavel` (IsUsable false, motivo "LoginKeyHex inválida").
- [ ] Rodar `dotnet test --filter RemoteRules` → falha; implementar; passa.
- [ ] Commit.

### Task 2: Modelo de dados

**Files:**
- Modify: `src/NetMap.Server/Data/Entities.cs`, `src/NetMap.Server/Data/AppDb.cs`
- Create: migration `AcessoRemoto`
- Test: `tests/NetMap.Tests/Server/RemoteTests.cs` (fixture Postgres)

**Interfaces:**
- Produces: `Tenant.RemoteKeyHash|RemoteKeyPrefix|RemoteKeyCreatedAt`, `Tenant.MeshGroupId` (string?); `RemoteSettings : ITenantOwned { Guid Id; Guid TenantId; bool PromptUser = true; bool AllowFiles = false; }` (1 por tenant, índice único); `RemoteNode : ITenantOwned { Guid Id; TenantId; string MeshNodeId (único por tenant); Guid? DeviceId (FK SetNull); string Hostname; string[] Ips; bool Online; string? LoggedUser; DateTimeOffset? LastSeenAt; DateTimeOffset UpdatedAt; }`; `RemoteSession : ITenantOwned { Guid Id; TenantId; Guid? DeviceId (SetNull); string DeviceName; Guid UserId; string UserName; string? PcUser; DateTimeOffset StartedAt; DateTimeOffset? EndedAt; RemoteSessionResult Result }`; `enum RemoteSessionResult { Requested, Active, Accepted, Refused, Ended, Failed }`.
- [ ] Teste de isolamento: nós/sessões de tenant A invisíveis com contexto B; excluir Device zera `DeviceId` mas mantém sessão.
- [ ] `dotnet ef migrations add AcessoRemoto ...`; testes passam; commit.

### Task 3: Cliente do MeshCentral

**Files:**
- Create: `src/NetMap.Server/Services/Remote/IMeshClient.cs`, `MeshControlClient.cs`
- Test: `tests/NetMap.Tests/Server/MeshControlClientTests.cs` (servidor WebSocket fake em Kestrel de teste ou `IMeshTransport` fake)

**Interfaces:**
- Produces:
  ```csharp
  public sealed record MeshNode(string Id, string Name, string? Host, string[] Ips, bool Online, string? LoggedUser, int DesktopSessions);
  public interface IMeshClient {
    Task<string> EnsureGroupAsync(string? existingMeshId, string name, int consentFlags, CancellationToken ct); // devolve meshId (sem prefixo "mesh//")
    Task<string> EnsureUserAsync(Guid userId, string realName, CancellationToken ct);   // userid "user//ati-<guid N>"
    Task GrantAsync(string meshId, string meshUserId, long rights, CancellationToken ct);
    Task SetConsentAsync(string meshId, int consentFlags, CancellationToken ct);
    Task<IReadOnlyList<MeshNode>> ListNodesAsync(string meshId, CancellationToken ct);
  }
  ```
  `MeshControlClient` abre `InternalUrl + "/control.ashx?auth=" + cookie`, envia JSON com `responseid` e espera a resposta de mesmo `responseid` (timeout 15 s); comandos `createmesh` (meshtype 2), `adduser`, `addmeshuser`, `editmesh` (consent), `nodes`. Campos exatos conferidos em `meshuser.js` 1.3.2. Uma conexão por operação de sincronização (sem conexão eterna).
- [ ] Testes: `EnsureGroup_EnviaCreatemeshComNomeETipo2`, `EnsureGroup_ExistenteNaoRecria`, `ListNodes_MapeiaOnlineEUsuario` (resposta fake de `nodes` com `conn` bit 1 = online, `users[0]` = logado), `Timeout_LancaMeshUnavailableException`.
- [ ] Passa; commit.

### Task 4: Serviço de acesso remoto

**Files:**
- Create: `src/NetMap.Server/Services/Remote/RemoteService.cs`, `RemoteStatusPoller.cs` (BackgroundService, 30 s, por tenant com `MeshGroupId`)
- Test: `tests/NetMap.Tests/Server/RemoteTests.cs` (FakeMeshClient)

**Interfaces:**
- Consumes: Task 1–3; `InventoryService.Match(devices, host, domain, ips)` (tornar `internal`→ reutilizável se preciso).
- Produces:
  - `Task<EnrollResult> EnrollAsync(AppDb db, Guid tenantId, EnrollRequest req, CancellationToken ct)`; `EnrollRequest(string Hostname, string? Domain, string[]? Ips)`; `EnrollResult(bool Install, string? Reason, string? AgentUrl, string? MeshId)` — `Install=false, Reason="Computador não cadastrado no Ativos TI"` quando `Match` não acha device; `AgentUrl = PublicUrl + "/meshagents?id=4&meshid=" + meshId + "&installflags=0"`.
  - `Task<string> StartSessionAsync(AppDb db, Guid tenantId, User admin, Guid deviceId, CancellationToken ct)` → URL `PublicUrl/?login=<cookie>&gotonode=<node//id>&viewmode=11&hide=...`; grava `RemoteSession(Requested)`; erros: `RemoteException("Agente remoto não instalado neste equipamento")`, `("Computador desligado ou sem rede")`, `MeshUnavailableException` → 503 "Acesso remoto indisponível: o serviço do servidor não respondeu".
  - `Task SyncAsync(AppDb db, Guid tenantId, CancellationToken ct)`: upsert `RemoteNode`, relink por `Match`, fecha sessões `Requested/Active` sem sessão desktop no nó há > 2 min (`Ended`).
  - `Task ApplySettingsAsync(...)`: `SetConsentAsync` + `GrantAsync` para usuários espelho existentes.
  - `RemoteSummary(bool Installed, bool Online, string? LoggedUser, DateTimeOffset? LastSeenAt, string? InUseBy)` para `DeviceDto.Remote`.
- [ ] Testes (Review Focus 1, 2, 4): `Enroll_NaoCadastrado_NaoInstala`, `Enroll_CadastradoPorIp_DevolveAgentUrlDoGrupoDoTenant`, `StartSession_GeraCookieUnicoERegistraHistorico` (2 chamadas → 2 sessões, cookies diferentes), `StartSession_MeshFora_Lanca503`, `Sync_DoisTenantsMesmoHostname_NaoMistura`, `Sync_SemSessao_EncerraHistorico`.
- [ ] Passa; commit.

### Task 5: Endpoints, wiring e contrato

**Files:**
- Create: `src/NetMap.Server/Endpoints/RemoteEndpoints.cs`
- Modify: `Program.cs` (options `Remote`, `IMeshClient`, poller só se utilizável, rate limit "remote-enroll" 60/min/IP, `MapRemote()`), `ManagementEndpoints.cs` (`DeviceDto.Remote`), `Services/Tenancy.cs` (`Keys.NewRemoteKey()` → `atr_`), `docs/api-contract.md`
- Test: `RemoteTests.cs` (WebApplicationFactory, como os testes de endpoints existentes)

**Interfaces:**
- Rotas: `POST /api/remote/enroll` (header `X-Remote-Key`) → `EnrollResult` / 401; admin: `GET /api/remote` → `RemoteStatus(bool Enabled, string? Problem, bool Configured, string? KeyPrefix, DateTimeOffset? KeyCreatedAt, string ServerUrl, int Installed, int Online, int Computers, RemoteSettingsDto Settings)`; `PUT /api/remote/settings` `{promptUser, allowFiles}`; `POST /api/remote/key` → `{key}`; `POST /api/remote/devices/{id}/session` → `{url}`; `GET /api/remote/sessions?take=100` → histórico; `GET /api/remote/unlinked` → nós sem equipamento. Com `Remote:Enabled=false`: `GET /api/remote` → `{enabled:false}` e o resto 404.
- [ ] Testes: enroll sem chave 401; chave certa não cadastrado 200 `install:false`; Viewer em `/session` → 403; `GET /devices` com remote desligado não tem `remote`.
- [ ] Passa; contrato atualizado; commit.

### Task 6: Telas

**Files:**
- Modify: `web/src/api/types.ts`, `web/src/api/index.ts`, `web/src/pages/DevicesPage.tsx` (coluna "Acesso remoto" só se `remote.enabled`; export ganha coluna), `web/src/App.tsx`, `web/src/components/AdminLayout.tsx`, `web/src/styles/admin.css`
- Create: `web/src/lib/remote.ts` (`remoteCell(summary, now) → {kind:'connect'|'offline'|'inuse'|'none'|'na', text, hint}`), `web/src/pages/RemoteSettingsPage.tsx` (KPIs, chave+GPO, regras: "Pedir permissão" e "Enviar/baixar arquivos" editáveis; "Faixa vermelha" fixa ligada; "Conectar direto se ninguém logado" e "Encerrar sessão parada" só leitura com "definido na instalação do servidor"; histórico; PCs sem cadastro)
- [ ] Conectar: `POST` → `window.open(url, '_blank', 'noopener')` aberto **antes** do await (evita bloqueio de pop-up: abrir aba vazia e depois `location` = url); erro mostra toast pt-BR.
- [ ] `npm run build` sem erros; commit.

### Task 7: Scripts de instalação

**Files:**
- Create: `deploy/remoto/install-meshcentral.ps1`, `deploy/remoto/uninstall-meshcentral.ps1`, `deploy/remoto/install-remoto.ps1`, `deploy/remoto/uninstall-remoto.ps1` (ASCII)
- Modify: `deploy/publish.sh`, `deploy/publish.ps1` (servidor zip leva `remoto/install-meshcentral.ps1`; agente zip leva `remoto/install-remoto.ps1` + uninstall), `deploy/iis/install-iis.ps1` (preserva chaves `Remote:*` existentes)
- install-meshcentral: params `-Porta 4430`, `-CertificateThumbprint`, `-ConectarSemUsuario $true`, `-MinutosInatividade 15`, `-AtivosTIPath C:\AtivosTI`; instala Node LTS fixo (MSI oficial, versão fixa) se ausente; `npm install meshcentral@1.3.2` em `C:\AtivosTI\remoto`; gera `config.json` (Global Constraints + `consentMessages {title:"Ativos TI - Acesso remoto", consentTimeout:30, autoAcceptIfNoUser}`, `agentCustomization`, `desktopPrivacyBarText`, `userSessionIdleTimeout`, `newAccounts:false`, `allowLoginToken:true`, `loginCookieEncryptionKey` gerada 80 bytes); cria `ativosti-svc` com `--createaccount ... --admin` (senha aleatória descartada); registra serviço Windows `AtivosTIRemoto` display "Ativos TI - Acesso remoto (servidor)" (`node meshcentral --install` ou `New-Service` com `node.exe`) ; firewall 4430; escreve `Remote:*` em `appsettings.Production.json` (UTF-8 sem BOM) e recicla o pool; testa `https://127.0.0.1:4430/` . Re-rodar = atualizar mantendo chave.
- install-remoto (PC): `-ServerUrl -Key` (ou `ATIVOSTI_REMOTE_KEY`); `POST /api/remote/enroll`; `install:false` → log e `exit 0`; baixa `agentUrl` para `%TEMP%`, confere assinatura Authenticode válida, `-fullinstall`; serviço já presente e `.msh` com mesmo MeshID → nada; log `C:\ProgramData\AtivosTI\Remoto\install.log`.
- [ ] Testar sintaxe com pwsh (`DOTNET_ROLL_FORWARD=Major ~/.dotnet/tools/pwsh`) e a geração do `config.json` com `-SomenteGerarConfig` num diretório temporário; commit.

### Task 8: Prova ponta a ponta e docs

- [ ] No container: `npm install meshcentral@1.3.2` no scratchpad, `config.json` gerado pela mesma lógica (porta 4430, cert próprio), `--createaccount ativosti-svc --admin`; servidor Ativos TI com `Remote:*` apontando; conferir: grupo criado, usuário espelho, `/api/remote/devices/{id}/session` devolve URL que abre a página do MeshCentral logada (Playwright) e o mesmo URL falha na 2ª vez; agente Linux (`meshagents?id=6`) conectado aparece como online e vinculado ao equipamento pelo IP.
- [ ] `openssl s_client -connect 127.0.0.1:4430 -tls1_2 -cipher AES128-GCM-SHA256` falha; `-cipher ECDHE-RSA-AES256-GCM-SHA384` conecta.
- [ ] Docs: `docs/instalacao/12-acesso-remoto.md`, `02-instalar-servidor-iis.md` (porta 4430/serviço), `07-solucao-de-problemas.md`, `01-visao-geral.md`, `README.md`, `CLAUDE.md` (mapa + config `Remote:*`), `deploy/README.md`, `docs/PENDENTES.md`, spec → "aprovado (implementado)".
- [ ] `dotnet test` (Postgres ligado) + `npm run build`; commit e push em `ativos-ti`.

# Operadoras e vários links por filial — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Cadastro de operadoras e vários links (principal/backup) por filial, com status, avisos e SLA corretos.

**Architecture:** `Device.IsLink` substitui `Site.GatewayDeviceId` como fonte da verdade; uma regra pura
(`SiteRules.CombinedLink`) junta o status dos links da filial e alimenta as regras atuais no lugar do "status do
gateway". Um helper de servidor (`SiteLinks`) responde "quais são os links da filial / estão todos fora?" para
painel, ingestão, SLA e relatório. Operadoras viram entidade por empresa (`LinkProvider`).

**Tech Stack:** .NET 10 / EF Core + Npgsql / xUnit + `PostgresFixture`; React 18 + TS + Vite.

**Spec:** `docs/superpowers/specs/2026-12-04-operadoras-multi-link-design.md` (aprovado). Leia o spec do SLA
(`docs/superpowers/specs/2026-12-03-sla-design.md`) para as regras de absorção/escalonamento que mudam aqui.

## Global Constraints

- Texto de UI, avisos, e-mails em **pt-BR**; enums em inglês no JSON (`JsonDefaults`: camelCase, enums string).
- Toda entidade nova tem `TenantId` + filtro global em `AppDb`; `IgnoreQueryFilters` proibido nos handlers.
- **Protocolo do agente intocado** (`NetMap.Shared/Protocol.cs`, `/api/agent/*`): só o valor de `IsGateway` muda (vários `true` por filial).
- Nunca editar migration aplicada; uma migration nova `OperadorasMultiLink` com conversão de dados.
- `Site.GatewayDeviceId` e `Site.LinkProvider` ficam no banco, sem uso de escrita (compatibilidade); não remover.
- Sem verde enganoso: filial com algum link fora nunca é `Ok`. Sem enxurrada: equipamentos só ficam "sem acesso"/silenciados com **todos** os links fora.
- Nome da operadora: 1–60 caracteres, único na empresa (sem diferenciar maiúsculas/acentos — `SiteNames.Normalize`). Circuito ≤ 60. Velocidade 1–100000 Mb. Prazo do contrato 0,25–720 h. Telefone ≤ 40, e-mail ≤ 120 (formato simples), contrato ≤ 60, observações ≤ 500.
- Textos fixos (exatos): `Funcionando no backup ({operadora})` (sem operadora: `Funcionando no backup`);
  aviso `Link principal fora – {filial} no backup ({operadora})`; `Link backup fora – {filial}`; `LINK FORA – {filial}` (como hoje).
- `dotnet test` todo verde e `cd web && npm run build` sem erro antes de cada commit. Atualizar docs na mesma mudança (Task 8).

## Review Focus

1. Filial com **um único link** (todas as instaladas hoje) deve se comportar exatamente como antes (status, avisos, SLA, relatório) — Task 2/4/5/6 têm teste de regressão de 1 link.
2. Link **desativado ou fora de "O que monitorar"** gravado como Down não pode deixar a filial em "Link fora" nem silenciar equipamentos — teste em Task 1 (regra recebe só links monitorados) e Task 5.
3. Os dois links caem **no mesmo lote** de leitura (ou o backup cai segundos depois do principal) — o segundo é o "último": incidente Crítico, aviso `LINK FORA`, absorção dos equipamentos — teste em Task 4 e Task 5.
4. Excluir uma operadora com links / excluir um link com incidente aberto — links ficam "sem operadora", incidente já aberto mantém a operadora congelada; relatório não quebra — teste em Task 3 e Task 6.
5. Migração com `LinkProvider` de texto repetido em grafias diferentes ("vivo", "Vivo ") vira **uma** operadora; filial com operadora mas sem porta de entrada não perde o nome — teste em Task 2.

---

### Task 1: Regras puras de link

**Files:**
- Modify: `src/NetMap.Shared/StatusRules.cs` (classe `SiteRules`)
- Modify: `src/NetMap.Shared/SlaRules.cs`
- Test: `tests/NetMap.Tests/Shared/` (arquivo existente das regras de site; crie `LinkRulesTests.cs` se preferir)

**Interfaces:**
- Produces: `SiteRules.CombinedLink(IReadOnlyCollection<DeviceStatus> monitoredLinks) -> DeviceStatus?`;
  `SlaRules.LinkLevel(bool isPrimary, bool anotherLinkUp) -> SlaLevel`; `enum LinkRole { Primary = 0, Backup = 1 }` em `NetMap.Shared/Enums.cs`.

- [ ] **Step 1: Testes**

```csharp
[Theory]
[InlineData(new DeviceStatus[0], null)]
[InlineData(new[] { DeviceStatus.Down }, DeviceStatus.Down)]
[InlineData(new[] { DeviceStatus.Down, DeviceStatus.Down }, DeviceStatus.Down)]
[InlineData(new[] { DeviceStatus.Down, DeviceStatus.Up }, DeviceStatus.Degraded)]
[InlineData(new[] { DeviceStatus.Degraded, DeviceStatus.Up }, DeviceStatus.Degraded)]
[InlineData(new[] { DeviceStatus.Unknown, DeviceStatus.Unknown }, DeviceStatus.Unknown)]
[InlineData(new[] { DeviceStatus.Down, DeviceStatus.Unknown }, DeviceStatus.Degraded)] // um ainda pode estar no ar: não é "todos fora"
[InlineData(new[] { DeviceStatus.Up, DeviceStatus.Up }, DeviceStatus.Up)]
public void Combined_link(DeviceStatus[] links, DeviceStatus? expected) => Assert.Equal(expected, SiteRules.CombinedLink(links));

[Fact] public void One_link_down_of_two_is_warning_not_linkdown()
    => Assert.Equal(SiteStatus.Warning, SiteRules.Site(SiteRules.CombinedLink([DeviceStatus.Down, DeviceStatus.Up]),
        [DeviceStatus.Down, DeviceStatus.Up, DeviceStatus.Up]));
[Fact] public void Device_is_unreachable_only_when_all_links_down()
{
    Assert.Equal(DeviceStatus.Down, SiteRules.Effective(DeviceStatus.Down, false, SiteRules.CombinedLink([DeviceStatus.Down, DeviceStatus.Up])));
    Assert.Equal(DeviceStatus.Unreachable, SiteRules.Effective(DeviceStatus.Down, false, SiteRules.CombinedLink([DeviceStatus.Down, DeviceStatus.Down])));
}
[Theory]
[InlineData(true, true, SlaLevel.Critical)] [InlineData(true, false, SlaLevel.Critical)]
[InlineData(false, true, SlaLevel.High)]    [InlineData(false, false, SlaLevel.Critical)]
public void Link_level(bool primary, bool otherUp, SlaLevel expected) => Assert.Equal(expected, SlaRules.LinkLevel(primary, otherUp));
```

- [ ] **Step 2:** `dotnet test --filter "Combined_link|Link_level|One_link_down|Device_is_unreachable"` → FAIL (não compila).
- [ ] **Step 3:** Implementar. `CombinedLink`: vazio→null; todos Down→Down; algum Down/Degraded→Degraded; todos Unknown→Unknown; senão Up. "Monitorados" é responsabilidade de quem chama (documente no XML doc).
- [ ] **Step 4:** testes passam; `dotnet test` todo verde.
- [ ] **Step 5:** commit `feat(shared): regras de vários links por filial`.

---

### Task 2: Modelo, migração e `SiteLinks` (comportamento igual com 1 link)

**Files:**
- Modify: `src/NetMap.Server/Data/Entities.cs`, `AppDb.cs`; Create migration `OperadorasMultiLink` (`dotnet ef migrations add OperadorasMultiLink --project src/NetMap.Server --output-dir Data/Migrations`)
- Create: `src/NetMap.Server/Services/SiteLinks.cs`
- Modify (trocar `Site.GatewayDeviceId` por `SiteLinks`/`Device.IsLink`): `Endpoints/AgentEndpoints.cs`, `Endpoints/ManagementEndpoints.cs` (inclui `SetGatewayAsync`, exclusão de equipamento, troca de filial, `ToDto(Site)`), `Services/Dashboard.cs`, `Services/Ingestion.cs`, `Services/SlaTracker.cs`, `Services/SlaReport.cs`, `Services/Seeder.cs`, Zabbix import (procure `GatewayDeviceId` em `src/NetMap.Server`)
- Test: `tests/NetMap.Tests/Server/LinkMigrationTests.cs` (novo), ajustar seeds de `SlaTrackerTests`/`SlaReportTests`/`TenantIsolationTests` (`site.GatewayDeviceId = gw.Id` → `gw.IsLink = true`)

**Interfaces:**
- Produces (entidades):
  - `LinkProvider : ITenantOwned { Guid Id; Guid TenantId; string Name; string? SupportPhone; string? SupportEmail; string? ContractNumber; double? ContractRepairHours; string? Notes; DateTimeOffset CreatedAt }` — índice único `(TenantId, Name)`, filtro global, `DbSet LinkProviders`.
  - `Device`: `bool IsLink`; `Guid? LinkProviderId` (FK → LinkProvider, `OnDelete SetNull`); `LinkRole LinkRole` (padrão Primary); `string? CircuitId` (60); `int? BandwidthMbps`.
  - `SlaIncident`: `Guid? LinkProviderId` (congelado na abertura, sem FK); `string? CircuitId`; `LinkRole? LinkRole`.
- Produces (`SiteLinks`, construído a partir de dispositivos já carregados — sem I/O próprio além do `LoadAsync`):
  - `static Task<SiteLinks> LoadAsync(AppDb db, Guid tenantId, IEnumerable<Guid>? siteIds, MonitoringScope scope, CancellationToken ct)`
  - `IReadOnlyList<Device> LinksOf(Guid siteId)` (só links **monitorados**, `IsMonitored`); `bool IsLink(Guid deviceId)`;
  - `DeviceStatus? Combined(Guid siteId, Func<Guid, DeviceStatus?> statusOf)` → `SiteRules.CombinedLink` dos links monitorados;
  - `Guid? PrimaryLinkId(Guid siteId)` (primeiro Primary por nome; senão primeiro link) — usado no `SiteDto.gatewayDeviceId` de compatibilidade.

- [ ] **Step 1: Teste de migração** (`LinkMigrationTests`, com seu próprio banco temporário como `PostgresFixture`): migrar até a migration anterior (`IMigrator.MigrateAsync("<nome da última migration atual>")`), inserir via SQL: empresa A com filiais F1 (gateway G1, LinkProvider `"Vivo"`), F2 (gateway G2, `"vivo "`), F3 (sem gateway, `"Claro"`), F4 (gateway G4, sem operadora); empresa B com F5 (gateway G5, `"Vivo"`). Migrar até a nova. Afirmar:
  - `G1.IsLink && G2.IsLink && G4.IsLink && G5.IsLink`; nenhum outro device com `IsLink`.
  - empresa A tem exatamente as operadoras `{"Vivo", "Claro"}` (grafia da primeira ocorrência, aparada); empresa B tem `{"Vivo"}` (id diferente da de A).
  - `G1.LinkProviderId == G2.LinkProviderId == Vivo(A)`; `G4.LinkProviderId == null`; `Claro(A)` existe sem link (F3 sem gateway não perde o nome).
- [ ] **Step 2:** rodar → FAIL.
- [ ] **Step 3:** entidades + `AppDb` + migration; a conversão vai no `Up` como `migrationBuilder.Sql(...)` (PostgreSQL): `UPDATE "Devices" SET "IsLink" = true FROM "Sites" WHERE "Sites"."GatewayDeviceId" = "Devices"."Id"`; `INSERT INTO "LinkProviders"` um por `(TenantId, lower(btrim(LinkProvider)))` com `gen_random_uuid()` e o nome aparado da primeira filial por nome; `UPDATE "Devices"` setando `LinkProviderId` pelo par empresa+nome normalizado. `Down` remove colunas/tabela.
- [ ] **Step 4:** `SiteLinks` e troca de todos os usos de `GatewayDeviceId` (leitura) por `SiteLinks`/`IsLink`. Neste task o comportamento de status/SLA continua "um link": onde o código usava `gatewayStatus`, use `links.Combined(siteId, ...)` (com 1 link é idêntico). `SetGatewayAsync` vira `d.IsLink = input.IsGateway` (o campo `isGateway` do `DeviceInput` continua aceito = "é link"). `SiteInput.GatewayDeviceId` (compatibilidade): se vier preenchido, marca esse device como link (não desmarca os outros). `SiteDto.GatewayDeviceId = links.PrimaryLinkId(site.Id)`; `SiteDto.LinkProvider` = nome da operadora do link principal (ou o texto antigo se não houver). Agente: `IsGateway = device.IsLink`.
- [ ] **Step 5:** `dotnet test` todo verde (os testes de SLA/relatório existentes, com seeds ajustados, são a regressão de "1 link").
- [ ] **Step 6:** commit `feat: links da filial no equipamento e cadastro de operadoras (modelo + migração)`.

---

### Task 3: API de operadoras e dos campos de link

**Files:**
- Modify: `src/NetMap.Server/Endpoints/ManagementEndpoints.cs` (ou crie `Endpoints/ProviderEndpoints.cs` e registre em `Program.cs`)
- Modify: `src/NetMap.Server/Services/Names.cs` (validação)
- Test: `tests/NetMap.Tests/Server/ServerLogicTests.cs`, `TenantIsolationTests.cs`

**Interfaces:**
- Consumes: entidades da Task 2.
- Produces (rotas admin, contrato em `docs/api-contract.md` na Task 8):
  - `GET /api/providers` → `{ id, name, supportPhone, supportEmail, contractNumber, contractRepairHours, notes, linkCount }[]` (ordenado por nome) — também liberado a `Viewer`? **Não**: só admin (o relatório traz o que o leitor precisa).
  - `POST /api/providers` / `PUT /api/providers/{id}` corpo `ProviderInput(string Name, string? SupportPhone, string? SupportEmail, string? ContractNumber, double? ContractRepairHours, string? Notes)` → dto | `400 {error}`.
  - `DELETE /api/providers/{id}` → `204`; links dela ficam `LinkProviderId = null` (FK SetNull); incidentes não mudam.
  - `DeviceDto`/`DeviceInput` ganham `linkProviderId: string|null`, `linkRole: "Primary"|"Backup"`, `circuitId: string|null`, `bandwidthMbps: number|null` (opcionais na entrada; ignorados/limpos quando `isGateway=false`). `linkProviderId` de outra empresa → `400 "Operadora não encontrada"`.
  - `ProviderRules.Validate(ProviderInput input, IEnumerable<string> otherNames) -> string?` em `Names.cs`.

- [ ] **Step 1: Testes** (`ProviderRules.Validate`, exatos): nome vazio → `"Informe um nome"`; 61 chars → `"Use no máximo 60 caracteres"`; `"VIVO"` com outro `"vivo"` → `"Já existe uma operadora com esse nome"`; e-mail `"x"` → `"E-mail do suporte inválido"`; prazo `0.1` ou `721` → `"Prazo do contrato entre 0,25 e 720 horas"`; válido → null. Isolamento (`TenantIsolationTests`): com o tenant A no contexto, `db.LinkProviders` não lista as de B; `Device.LinkProviderId` apontando para operadora de B é recusado pelo validador do endpoint (teste a função auxiliar que o endpoint usa, ex. `ProviderRules.BelongsAsync(db, id)`).
- [ ] **Step 2:** FAIL. **Step 3:** implementar. **Step 4:** verde.
- [ ] **Step 5:** commit `feat: API de operadoras e dados do link no equipamento`.

---

### Task 4: Painel, TV e avisos com vários links

**Files:**
- Modify: `src/NetMap.Server/Services/Dashboard.cs`, `Services/Ingestion.cs`
- Test: `tests/NetMap.Tests/Server/` (onde já há testes de ingestão/painel com `PostgresFixture`; crie `MultiLinkTests.cs`)

**Interfaces:**
- Consumes: `SiteLinks`, `SiteRules.CombinedLink`.
- Produces: `SiteView` ganha `IReadOnlyList<SiteLinkView> Links` com `record SiteLinkView(Guid DeviceId, string Name, string? Provider, LinkRole Role, DeviceStatus Status)` (ordem: Primary antes de Backup, depois nome) e `string? BackupNote` (o texto exato `Funcionando no backup ({operadora do link no ar})` quando há link fora e outro Up/Degraded; senão null). `GatewayStatus` do `SiteView` passa a ser o combinado; latência/perda = do primeiro link no ar.

- [ ] **Step 1: Testes** (ingestão real + `DashboardBuilder`):
  - `Primary_down_backup_up`: filial com L1 (Primary, Vivo) e L2 (Backup, Claro) Up + 1 impressora; L1 → Down ⇒ site `Warning`, `BackupNote == "Funcionando no backup (Claro)"`, impressora segue com status próprio (não Unreachable); fila de avisos tem 1 evento `Title == "Link principal fora – {filial} no backup (Claro)"`, `Level == High`.
  - `Backup_down_primary_up`: L2 → Down ⇒ aviso `"Link backup fora – {filial}"`, `High`.
  - `Both_down_same_batch`: L1 e L2 → Down no mesmo `ApplyAsync` + impressora Down ⇒ site `LinkDown`, impressora `Unreachable`, exatamente 1 aviso `LINK FORA – {filial}` (Critical) e nenhum aviso da impressora.
  - `Single_link_unchanged`: filial com 1 link → Down ⇒ `LINK FORA`, Critical, `LinkDown` (regressão).
  - `Disabled_link_ignored`: L2 desativado (Enabled=false) com estado Down gravado, L1 Up ⇒ site não é `LinkDown` nem `Warning` por causa de L2.
- [ ] **Step 2:** FAIL. **Step 3:** implementar (na ingestão, o "antes" e "depois" do combinado da filial decide: último link a cair → `LinkDown`/`LINK FORA`; volta de um link com a filial antes `LinkDown` → `LinkUp` "Link normalizado – {filial}" como hoje; queda/volta parcial → `DeviceDown`/`DeviceUp` com `High` e os títulos exatos). **Step 4:** verde.
- [ ] **Step 5:** commit `feat: status e avisos com link principal e backup`.

---

### Task 5: SLA com vários links

**Files:**
- Modify: `src/NetMap.Server/Services/SlaTracker.cs`, `Services/Ingestion.cs` (montagem de `SlaChange`)
- Test: `tests/NetMap.Tests/Server/SlaTrackerTests.cs`

**Interfaces:**
- Consumes: `SiteLinks`, `SlaRules.LinkLevel`.
- Produces: `SlaChange(Device Device, DeviceStatus Old, DeviceStatus New, bool IsGateway)` mantém a forma (`IsGateway` = é link monitorado). Incidente de link: `Cause = Operadora`, `Level = SlaRules.LinkLevel(role == Primary, outroLinkMonitoradoUpOuDegraded)` quando Down (Degraded continua `Warning`), `LinkProviderId/CircuitId/LinkRole` copiados do device na abertura.

- [ ] **Step 1: Testes** (estilo dos existentes):
  - `Backup_down_with_primary_up_opens_high_operadora`: Level High, Cause Operadora, `LinkProviderId` = Claro.
  - `Primary_down_with_backup_up_opens_critical_and_does_not_absorb`: impressora com incidente aberto há 1 min continua Open (só absorve com todos fora).
  - `Second_link_down_absorbs_and_blocks_escalation`: L1 Down, depois L2 Down ⇒ incidente da impressora aberto há ≤2 min vira Absorbed; impressora Degraded→Down depois disso não escala; impressora que cai depois não abre incidente.
  - `Last_link_return_opens_link_return_incidents`: com os dois fora e impressora Down, L1 volta ⇒ impressora ganha incidente `OpenedByLinkReturn` (como hoje com 1 link); se L2 ainda Down, L2 continua com seu incidente aberto.
  - `Both_links_down_same_batch_second_is_critical`: no mesmo lote, ambos Down ⇒ os dois incidentes Critical (nenhum ficou "com outro no ar" depois do lote; avalie o "outro link no ar" com os estados **após** o lote).
  - Os testes atuais de 1 link continuam verdes (regressão).
- [ ] **Step 2:** FAIL. **Step 3:** implementar: `LinkDown(siteId, deviceId)` vira "todos os links monitorados da filial, exceto este device se ele mesmo for link, estão Down" — **atenção**: para um device comum, é "combinado == Down". `Absorb`/`LinkReturned` disparam só na transição do combinado para/de `Down`. **Step 4:** verde.
- [ ] **Step 5:** commit `feat(sla): incidentes por link e absorção só com todos os links fora`.

---

### Task 6: Relatório de SLA e e-mail mensal

**Files:**
- Modify: `src/NetMap.Server/Services/SlaReport.cs`, `Services/SlaReportEmail.cs`
- Test: `tests/NetMap.Tests/Server/SlaReportTests.cs`

**Interfaces:**
- Produces (records — campos novos opcionais no fim para não quebrar chamadas):
  - `SlaSiteRow(..., string? Provider, ...)`: `Provider` = operadoras dos links da filial juntadas por `" + "` (ex.: `"Vivo + Claro"`).
  - `SlaProviderRow(Guid? ProviderId, string Provider, int Sites, double? AvailabilityPercent, int Outages, double? AvgRepairMinutes, int Late, int Links, string? SupportPhone, string? SupportEmail, string? ContractNumber, double? ContractRepairHours)`.
  - `SlaIncidentRow` ganha `string? Provider, string? CircuitId, LinkRole? LinkRole` (do incidente congelado; nome da operadora pelo id, ou `null` se ela foi excluída).
- Regras:
  - Disponibilidade da **filial** = período − tempo em que **todos** os links monitorados estavam Down (interseção dos intervalos de queda), descontando pausas como hoje. Filial sem link → fora da lista (como hoje).
  - Disponibilidade da **operadora** = soma dos períodos dos links dela − soma das quedas de cada link (por link, não por filial). `Sites` = filiais distintas com link dela; `Links` = quantidade de links.
  - `Late` da operadora: incidentes `Operadora` com `LinkProviderId` dela fora do prazo; se `ContractRepairHours` preenchido, conta também como fora quem passou desse prazo (duração do incidente > contrato), sem contar duas vezes.
  - Operadoras sem link e sem incidente no período não aparecem.

- [ ] **Step 1: Testes**:
  - `Site_availability_counts_only_when_all_links_down`: L1 Down 10:00–11:00, L2 Down 10:30–12:00 num dia ⇒ filial fora 30 min; Vivo (L1) fora 60 min; Claro (L2) fora 90 min.
  - `Single_link_report_unchanged`: regressão com os números de um teste existente.
  - `Contract_repair_hours_counts_late`: Vivo com contrato 2 h, queda de 3 h dentro do prazo do SLA de 4 h ⇒ `Late == 1`; sem contrato ⇒ `Late == 0`.
  - `Deleted_provider_keeps_incident_rows`: excluir a operadora depois do incidente ⇒ relatório gera sem erro, linha do incidente com `Provider == null`.
  - E-mail: `SlaReportEmail.Render` contém o telefone e o contrato da operadora (HTML-encoded).
- [ ] **Step 2:** FAIL. **Step 3:** implementar. **Step 4:** verde.
- [ ] **Step 5:** commit `feat(sla): relatório por operadora com contrato e vários links`.

---

### Task 7: Telas

**Files:**
- Create: `web/src/pages/ProvidersPage.tsx` (Configurações → Operadoras; rota `/configuracoes/operadoras`, NAV admin em `AdminLayout` ao lado de SLA)
- Modify: `web/src/api/types.ts`, `web/src/api/index.ts`, `web/src/components/DeviceForm.tsx`, `web/src/pages/SitesPage.tsx`, `web/src/pages/SiteDetailPage.tsx`, `web/src/pages/DevicesPage.tsx`, `web/src/pages/SlaPage.tsx`, `web/src/components/dashboard/*` (cartão/destaques: `BackupNote`), `web/src/components/GettingStarted.tsx`, `web/src/lib/scan.ts`, `web/src/mock/demoSnapshot.ts` (tipos)

**Interfaces:** consome as rotas/campos das Tasks 3, 4 e 6.

- [ ] **Step 1:** Operadoras: lista (nome, telefone, e-mail, contrato, prazo do contrato, nº de links), criar/editar em formulário, excluir com confirmação `Excluir a operadora "{nome}"? Os {n} links ficam sem operadora.`.
- [ ] **Step 2:** `DeviceForm`: o check vira **"Link da filial (porta de entrada)"** com ajuda `Se todos os links da filial caírem, ela fica LINK FORA.`; marcado mostra operadora (select do cadastro + opção `+ Nova operadora` que abre criação rápida só com nome), papel (Principal/Backup), circuito, velocidade (Mb).
- [ ] **Step 3:** `SitesPage` formulário: troca o select "Porta de entrada" e o campo "Operadora do link" por uma lista somente leitura dos links (`Vivo · Principal · 200 Mb · circ. ABC123`), com texto `Marque "Link da filial" no cadastro do equipamento.`; sem links: `Nenhum link cadastrado.`. Coluna da lista de filiais mostra os nomes das operadoras.
- [ ] **Step 4:** Tag `LINK · PRINCIPAL`/`LINK · BACKUP` em Equipamentos e Detalhe da filial (no lugar de `PORTA DE ENTRADA`); detalhe da filial lista os links com status.
- [ ] **Step 5:** Painel/TV: com `backupNote`, o cartão mostra a nota em laranja (texto exato do servidor).
- [ ] **Step 6:** SLA → Operadoras: cartão com telefone/e-mail/contrato/"prazo do contrato: N h" e "links"; tabela de quedas ganha colunas Circuito e Papel, operadora vinda de `incident.provider`; aviso de vazio passa a `Cadastre as operadoras em Configurações → Operadoras e marque os links no cadastro dos equipamentos.`.
- [ ] **Step 7:** `npm run build` ok; screenshots (deviceScaleFactor 2) de Operadoras, formulário do equipamento com link, filial com 2 links, cartão "no backup" e SLA → Operadoras **para o usuário aprovar antes de publicar versão**.
- [ ] **Step 8:** commit `feat(web): operadoras e links principal/backup`.

---

### Task 8: Demonstração, Zabbix e documentação

**Files:**
- Modify: `src/NetMap.Server/Services/Seeder.cs` (demo: 3 operadoras com telefone/contrato; 2 filiais com Principal+Backup; uma com o principal fora; só em dataset de demo novo, como o SLA)
- Modify: Zabbix import (porta de entrada sugerida → `IsLink`, operadora vazia)
- Modify: `docs/api-contract.md`, `docs/superpowers/specs/2026-11-30-netmap-monitoramento-design.md` (status da filial com vários links), `docs/superpowers/specs/2026-12-03-sla-design.md` (seção Operadora), `docs/superpowers/specs/2026-12-04-operadoras-multi-link-design.md` (Status: implementado), `docs/instalacao/04-primeiro-acesso.md` (links e operadoras), `05-avisos-email-teams-telegram.md` (avisos de link principal/backup), `10-sla.md`, `CLAUDE.md` (mapa: `SiteLinks`, `LinkProvider`)

- [ ] **Step 1:** Seeder + teste existente de seed (se houver) verde; subir em Development e conferir que o demo mostra "Funcionando no backup".
- [ ] **Step 2:** Docs.
- [ ] **Step 3:** `dotnet test` + `npm run build`; commit `docs: operadoras e vários links por filial`.

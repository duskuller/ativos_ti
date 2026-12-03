# SLA de incidentes — plano de implementação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Cada queda vira automaticamente um incidente com prazo; tela SLA com período escolhível e versão para
imprimir; relatório mensal por e-mail (HTML) para a diretoria.

**Architecture:** Regras puras em `NetMap.Shared/SlaRules.cs` (tempo contado com horário comercial e pausas,
atraso com escalada, resumo do período, disponibilidade). No servidor, `SlaTracker` abre/escala/encerra
`SlaIncident` a partir das mudanças que a `IngestionService` já detecta; o `AgentWatchdog` grava `MonitoringGap`;
`SlaReportBuilder` monta o relatório; `SlaMonthlyReporter` (BackgroundService) envia o e-mail no dia 1º.
Web: página `/sla` (Admin e Visualização) e `/configuracoes/sla` (Admin).

**Tech Stack:** .NET 10, EF Core + Npgsql, xUnit, React 18 + TS (Vite), MailKit (já existente).

**Spec:** `docs/superpowers/specs/2026-12-03-sla-design.md` (leia antes de cada tarefa).

## Global Constraints

- Prazos padrão: Crítico **240 min**, Alto **480 min**, Atenção **1440 min**; horário comercial padrão **08:00–18:00, seg–sáb**; fuso padrão **`America/Fortaleza`**; meta de disponibilidade padrão **99,5%**; quadro na TV **desligado** por padrão.
- Absorção pelo link: equipamento que cai **até 2 min antes** ou durante a queda do link da filial não vira incidente próprio.
- Só `Up` encerra como resolvido; `Unknown`/`Unreachable` continuam o incidente; equipamento excluído/desativado/não monitorado → **cancelado**, fora do %.
- Conta uma vez: no prazo → período da **resolução**; fora do prazo → período em que o **prazo venceu**.
- Escalada: novo prazo conta da escalada, **nunca termina depois do prazo original**.
- Tempo de `MonitoringGap` pausa o cronômetro e sai do denominador da disponibilidade.
- Multiempresa: toda entidade nova tem `TenantId` + `HasQueryFilter` em `AppDb`; serviços em segundo plano filtram por empresa explicitamente.
- Não alterar o protocolo do agente. Textos de tela e e-mail em pt-BR; JSON via `JsonDefaults` (enums como string).
- Sem biblioteca de PDF: impressão pelo navegador (`window.print()` + CSS `@media print`).
- Atualizar no mesmo trabalho: `docs/api-contract.md`, o desenho da fase 1, `docs/instalacao/10-sla.md` (novo), README (linha de recursos), CLAUDE.md (mapa do projeto).
- `dotnet test` e `cd web && npm run build` passando ao fim de cada tarefa.

## Review Focus

1. **Empresa recém-instalada / período sem incidentes** → % aparece como "—" (nunca 100% nem NaN); e-mail diz "Nenhum incidente no período". Teste em Task 1 (`Summarize_empty_has_null_percent`) e Task 6 (render vazio).
2. **Período inválido** (de > até, datas malformadas, mais de 366 dias) → 400 com mensagem em pt-BR. Teste em Task 5.
3. **Configuração inválida** (prazo ≤ 0 ou > 43200 min, fim ≤ início, nenhum dia, fuso inexistente, meta fora de 90–100, e-mail inválido) → 400. Teste em Task 5.
4. **Reinício do servidor no dia 1º ou falha do SMTP** → relatório mensal sai uma vez só; falha não marca como enviado e tenta de novo no próximo ciclo. Teste em Task 6.
5. **Nome de filial/equipamento com HTML** (`<script>`) no e-mail → aparece escapado. Teste em Task 6.

---

### Task 1: Regras puras do SLA (Shared)

**Files:**
- Create: `src/NetMap.Shared/SlaRules.cs`
- Test: `tests/NetMap.Tests/SlaRulesTests.cs`

**Interfaces:**
- Produces:
  - `public enum SlaLevel { Critical, High, Warning }`, `public enum SlaCause { Ti, Operadora }`, `public enum SlaOutcome { OpenOnTime, OpenLate, OnTime, Late }`
  - `public sealed record Interval(DateTimeOffset Start, DateTimeOffset End)`
  - `public sealed record SlaCalendar(string TimeZoneId, bool BusinessHoursOnly, TimeOnly Start, TimeOnly End, IReadOnlyList<DayOfWeek> Days)` com `string Serialize()` e `static SlaCalendar Parse(string)`; `static SlaCalendar Default` (24×7, `America/Fortaleza`, 08:00–18:00, seg–sáb). Formato: `"America/Fortaleza|24x7"` ou `"America/Fortaleza|08:00-18:00|1,2,3,4,5,6"` (números = `DayOfWeek`).
  - `public sealed record SlaFacts(DateTimeOffset StartedAt, DateTimeOffset? EndedAt, int TargetMinutes, DateTimeOffset? EscalatedAt, int? EscalatedTargetMinutes, SlaCalendar Calendar)`
  - `public sealed record SlaEvaluation(SlaOutcome Outcome, TimeSpan Counted, TimeSpan? Remaining, DateTimeOffset? DecidedAt)` — `DecidedAt` = fim (no prazo) ou instante em que venceu (atrasado); null se aberto no prazo.
  - `static class SlaRules`:
    - `TimeSpan Counted(DateTimeOffset from, DateTimeOffset to, SlaCalendar cal, IReadOnlyList<Interval> pauses)`
    - `DateTimeOffset ReachAt(DateTimeOffset from, int minutes, SlaCalendar cal, IReadOnlyList<Interval> pauses)` — instante em que o tempo contado a partir de `from` atinge `minutes`.
    - `SlaEvaluation Evaluate(SlaFacts f, DateTimeOffset now, IReadOnlyList<Interval> pauses)` — vence em `min(ReachAt(start, target), ReachAt(escalatedAt, escalatedTarget))`.
    - `SlaLevel LevelFor(bool isGateway, bool isCritical, DeviceStatus status)` — gateway ou crítico + Down → Critical; Down → High; Degraded → Warning (Degraded de gateway = Warning).
    - `int TargetFor(SlaLevel level, int critical, int high, int warning)`
    - `bool IsStricter(SlaLevel a, SlaLevel b)` (Critical > High > Warning)
    - `double? OnTimePercent(int onTime, int late)` → null quando `onTime + late == 0`; arredonda 1 casa.
    - `double AvailabilityPercent(TimeSpan period, TimeSpan down, TimeSpan unmonitored)` — `100 × (1 − down/(period − unmonitored))`, limitado 0–100, 2 casas; 100 se denominador ≤ 0.
    - `TimeSpan AllowedDowntime(TimeSpan period, double targetPercent)`

- [ ] **Step 1: Write the failing tests** (`SlaRulesTests`), com estas asserções:
  - `Counted_24x7_is_wall_time`: 10:00→14:30 = 4h30.
  - `Counted_business_hours_skips_night_and_sunday`: calendário 08–18 seg–sáb, sábado 17:00 → segunda 09:00 (horário local Fortaleza) = 2h.
  - `Counted_subtracts_pauses`: 24×7, 10:00→14:00 com pausa 11:00–12:00 = 3h.
  - `ReachAt_business_hours_rolls_to_next_day`: sexta 17:00 + 240 min (08–18, seg–sáb) = sábado 11:00.
  - `Evaluate_resolved_within_target_is_on_time`: alvo 240, durou 3h → `OnTime`, `DecidedAt` = fim.
  - `Evaluate_late_decided_at_due_moment`: alvo 240, início 08:00, aberto às 13:00 → `OpenLate`, `DecidedAt` = 12:00; encerrado às 14:00 → `Late`, `DecidedAt` = 12:00.
  - `Evaluate_escalation_caps_at_original`: alvo 1440 início 00:00, escalada 20:00 para 480 → vence 24:00 (não 04:00 do dia seguinte); escalada 02:00 para 480 → vence 10:00.
  - `Evaluate_pause_extends_due`: alvo 240 início 08:00, pausa 09:00–10:00 → vence 13:00.
  - `LevelFor_rules`: (true,false,Down)=Critical; (false,true,Down)=Critical; (false,false,Down)=High; (false,false,Degraded)=Warning; (true,false,Degraded)=Warning.
  - `Summarize_empty_has_null_percent`: `OnTimePercent(0,0)` é null; `OnTimePercent(46,4)` = 92.0.
  - `Availability_excludes_unmonitored`: período 30 dias, down 3h, sem monitoramento 30 dias − 0 → valor esperado; período 10h, down 1h, sem monitoramento 5h → 80.0.
  - `Calendar_roundtrip`: `Parse(Serialize(x)) == x` para 24×7 e para horário comercial; `Parse` de fuso inexistente lança `ArgumentException`.
- [ ] **Step 2: Run** `dotnet test --filter SlaRulesTests` → FAIL (tipos não existem).
- [ ] **Step 3: Implement** `SlaRules.cs`. `Counted`/`ReachAt` percorrem o tempo em janelas: converta para o horário local do fuso, gere as janelas diárias (dia inteiro em 24×7; `Start–End` nos `Days`), subtraia as pausas, some/consuma minutos. Brasil não tem horário de verão, mas use `TimeZoneInfo.ConvertTime` sempre.
- [ ] **Step 4: Run** `dotnet test --filter SlaRulesTests` → PASS.
- [ ] **Step 5: Commit** `feat(sla): regras puras de prazo, pausas e disponibilidade`.

### Task 2: Dados (entidades + migração)

**Files:**
- Modify: `src/NetMap.Server/Data/Entities.cs`, `src/NetMap.Server/Data/AppDb.cs`
- Create: migração `SlaIncidentes` (`dotnet ef migrations add SlaIncidentes --project src/NetMap.Server --output-dir Data/Migrations`)
- Create: `src/NetMap.Server/Services/SlaSettingsStore.cs`
- Test: `tests/NetMap.Tests/Server/SlaTrackerTests.cs` (só o teste de settings nesta tarefa)

**Interfaces:**
- Produces:
  - `class SlaSettings : ITenantOwned { Guid TenantId (chave); int CriticalMinutes=240; int HighMinutes=480; int WarningMinutes=1440; bool BusinessHoursOnly=false; TimeOnly BusinessStart=08:00; TimeOnly BusinessEnd=18:00; int[] BusinessDays=[1..6]; string TimeZoneId="America/Fortaleza"; double AvailabilityTargetPercent=99.5; bool ReportEnabled=false; string? ReportRecipients; string? LastReportMonth /* "yyyy-MM" */; bool ShowOnTv=false; DateTimeOffset MeasuredSince; SlaCalendar ToCalendar() }`
  - `class SlaIncident : ITenantOwned { long Id; Guid TenantId; Guid DeviceId; Guid SiteId; SlaLevel Level; SlaCause Cause; DateTimeOffset StartedAt; DateTimeOffset? EndedAt; int TargetMinutes; DateTimeOffset? EscalatedAt; int? EscalatedTargetMinutes; string Calendar; SlaIncidentState State; string DeviceName; SlaFacts ToFacts() }` com `enum SlaIncidentState { Open, Resolved, Canceled, Absorbed }`; índices `(TenantId, DeviceId, State)` e `(TenantId, StartedAt)`.
  - `class MonitoringGap : ITenantOwned { long Id; Guid TenantId; DateTimeOffset StartedAt; DateTimeOffset? EndedAt }`
  - `Site.LinkProvider` (`string?`, até 60).
  - `SlaSettingsStore.GetOrCreateAsync(AppDb db, Guid tenantId, DateTimeOffset now, CancellationToken ct) : Task<SlaSettings>` — cria com `MeasuredSince = now` se não existir (é assim que começa a medição).
- [ ] **Step 1: Test** `Settings_created_once_with_measured_since` (usa `PostgresFixture`; pula se sem banco, como `TenantIsolationTests`): duas chamadas retornam a mesma linha; `MeasuredSince` = `now` da primeira; valores padrão iguais aos da seção Global Constraints.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement** entidades, `DbSet`s, filtros por empresa, migração (confira os `defaultValue` gerados: 240/480/1440/99.5/false/"America/Fortaleza"; não edite migração aplicada), `SlaSettingsStore`.
- [ ] **Step 4: Run** `dotnet test` → PASS (inclui `TenantIsolationTests`).
- [ ] **Step 5: Commit** `feat(sla): tabelas de incidentes, intervalos sem monitoramento e configurações`.

### Task 3: SlaTracker (abrir, escalar, absorver, encerrar)

**Files:**
- Create: `src/NetMap.Server/Services/SlaTracker.cs`
- Modify: `src/NetMap.Server/Services/Ingestion.cs` (chamar o tracker após `RecordOutageAsync`, antes do `SaveChangesAsync`), `src/NetMap.Server/Program.cs` (DI scoped), `tests/NetMap.Tests/Server/TenantIsolationTests.cs` (registrar `SlaTracker` no fixture)
- Test: `tests/NetMap.Tests/Server/SlaTrackerTests.cs`

**Interfaces:**
- Consumes: Task 1 (`SlaRules.LevelFor`, `TargetFor`, `IsStricter`), Task 2 (entidades, `SlaSettingsStore`).
- Produces: `public sealed record SlaChange(Device Device, DeviceStatus Old, DeviceStatus New, bool IsGateway)`; `SlaTracker(AppDb db).ApplyAsync(Guid tenantId, IReadOnlyList<SlaChange> changes, DateTimeOffset now, CancellationToken ct)` (não chama `SaveChanges`; a ingestão salva).
- Regras (ordem dentro de um lote: gateways primeiro):
  1. `New` Down/Degraded sem incidente aberto: se não é gateway e há incidente aberto do gateway da filial → não abre. Senão abre com `Level = LevelFor`, `Cause = gateway ? Operadora : Ti`, `TargetMinutes` e `Calendar` congelados das configurações.
  2. Gateway abre incidente → incidentes `Open` de outros equipamentos da mesma filial com `StartedAt >= now − 2 min` viram `Absorbed`.
  3. Incidente aberto e novo nível mais grave → `Level`, `EscalatedAt = now`, `EscalatedTargetMinutes`.
  4. `New == Up` → `EndedAt = now`, `State = Resolved`. `Unknown`/`Unreachable` → nada.
  5. Gateway `Up` → para equipamentos da filial com estado atual Down/Degraded e sem incidente aberto, abre incidente com `StartedAt = now`.
- [ ] **Step 1: Tests** (Postgres, com a `IngestionService` real e leituras simuladas):
  - `Link_down_creates_one_incident_and_absorbs_devices`: gateway + 15 equipamentos caem no mesmo lote → 1 incidente `Open` (Critical, Operadora).
  - `Device_down_one_minute_before_link_is_absorbed`: equipamento cai em t, gateway em t+60 s → incidente do equipamento `Absorbed`.
  - `Device_still_down_after_link_returns_gets_own_incident`: depois do gateway `Up`, equipamento continua Down → novo incidente High iniciado na volta.
  - `Degraded_then_down_is_one_escalated_incident`: Warning → Down → um incidente, `Level = High`, `EscalatedAt` preenchido.
  - `Unknown_keeps_incident_open` e `Up_resolves`.
  - `Targets_frozen_when_settings_change`: abre com 480; muda configuração para 60; incidente continua com 480.
  - `Tracker_scopes_by_tenant`: queda na empresa A não cria nada na B.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `dotnet test` → PASS.
- [ ] **Step 5: Commit** `feat(sla): incidentes automáticos a partir das quedas`.

### Task 4: Intervalos sem monitoramento

**Files:**
- Modify: `src/NetMap.Server/Services/AgentWatchdog.cs`, `src/NetMap.Server/Endpoints/AgentEndpoints.cs`
- Test: `tests/NetMap.Tests/Server/SlaTrackerTests.cs`

**Interfaces:**
- Produces: `MonitoringGapRecorder` (static) com `OpenIfNeededAsync(AppDb db, Guid tenantId, DateTimeOffset startedAt, CancellationToken ct)` (abre só se nenhum outro agente da empresa estiver online e não houver intervalo aberto) e `CloseAsync(AppDb db, Guid tenantId, DateTimeOffset now, CancellationToken ct)`.
- O vigia abre com `StartedAt = agent.LastSeen`; o `/api/agent/report` fecha quando o agente volta (`wasOffline`).
- [ ] **Step 1: Tests** `Gap_opens_once_per_tenant_and_closes_on_return`: dois agentes, um cai → sem intervalo; os dois caem → um intervalo; um volta → fechado.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement.** **Step 4: Run** `dotnet test` → PASS.
- [ ] **Step 5: Commit** `feat(sla): registra períodos sem monitoramento`.

### Task 5: Relatório e rotas

**Files:**
- Create: `src/NetMap.Server/Services/SlaReport.cs` (DTOs + `SlaReportBuilder`), `src/NetMap.Server/Endpoints/SlaEndpoints.cs`
- Modify: `src/NetMap.Server/Program.cs` (mapear rotas, DI), `src/NetMap.Server/Endpoints/ManagementEndpoints.cs` (`SiteDto`/`SiteInput` ganham `LinkProvider`, validado até 60 caracteres)
- Test: `tests/NetMap.Tests/Server/SlaReportTests.cs`

**Interfaces:**
- Consumes: Tasks 1–4.
- Produces:
  - `SlaReport(string TenantName, DateOnly From, DateOnly To, DateTimeOffset MeasuredSince, SlaTotals Totals, IReadOnlyList<SlaLevelRow> ByLevel, IReadOnlyList<SlaIncidentRow> Open, IReadOnlyList<SlaIncidentRow> Incidents, IReadOnlyList<SlaSiteRow> Sites, IReadOnlyList<SlaProviderRow> Providers, IReadOnlyList<SlaMonthRow> Months, double UnmonitoredHours, SlaTargetsDto Targets)`
  - `SlaTotals(double? OnTimePercent, double? TiPercent, double? OperadoraPercent, int OnTime, int Late, int OpenCount, int OpenLate, double? AvgResolutionMinutes, double AvailabilityPercent)`
  - `SlaIncidentRow(long Id, string SiteName, string DeviceName, SlaLevel Level, SlaCause Cause, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, SlaOutcome Outcome, double CountedMinutes, double? RemainingMinutes, DateTimeOffset? DueAt)`
  - `SlaSiteRow(Guid SiteId, string SiteName, string? Provider, double AvailabilityPercent, double TargetPercent, double DownMinutes, double AllowedMinutes)`; `SlaProviderRow(string Provider, int Sites, double AvailabilityPercent, int Outages, double? AvgRepairMinutes, int Late)`; `SlaLevelRow(SlaLevel Level, int TargetMinutes, int OnTime, int Late)`; `SlaMonthRow(string Month /* yyyy-MM */, double? OnTimePercent)` — só meses ≥ `MeasuredSince`, até 6.
  - `SlaReportBuilder(AppDb db).BuildAsync(Guid tenantId, DateOnly from, DateOnly to, DateTimeOffset now, CancellationToken ct) : Task<SlaReport>` — datas no fuso da empresa, `to` inclusivo.
  - Rotas: `GET /api/sla/report?from=yyyy-MM-dd&to=yyyy-MM-dd` (qualquer usuário logado); `GET/PUT /api/sla/settings` (admin; DTO `SlaSettingsDto` com todos os campos editáveis de `SlaSettings` + `MeasuredSince` só leitura); `POST /api/sla/report/send {from,to}` (admin, rate limit `emailtest`; usa a Task 6).
- Regras do relatório: incidentes `Absorbed` nunca aparecem; `Open` cujo equipamento foi excluído/desativado/não monitorado conta como cancelado; cada incidente conta no período do seu `DecidedAt` (Task 1); abertos no prazo só em `Open`; pausas = `MonitoringGap` da empresa.
- [ ] **Step 1: Tests:**
  - `Incident_counts_once_across_month_boundary`: vence em 30/11, resolvido em 02/12 → atrasado em novembro, ausente em dezembro.
  - `Canceled_and_absorbed_are_excluded`.
  - `Report_split_ti_and_operadora`.
  - `Report_is_tenant_scoped`.
  - `Report_empty_period_has_null_percent`.
  - `Invalid_period_returns_400` (de > até; `2026-13-01`; 367 dias) e `Invalid_settings_return_400` (prazo 0; 43201; fim ≤ início; dias vazios; fuso `Marte/Base`; meta 89; destinatário `x@`). Teste os validadores estáticos `SlaEndpoints.ValidatePeriod` / `ValidateSettings` (retornam `string?` com a mensagem pt-BR).
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement.** **Step 4: Run** `dotnet test` → PASS.
- [ ] **Step 5: Commit** `feat(sla): relatório por período e configurações`.

### Task 6: E-mail do relatório e envio mensal

**Files:**
- Create: `src/NetMap.Server/Services/SlaReportEmail.cs`, `src/NetMap.Server/Services/SlaMonthlyReporter.cs`
- Modify: `src/NetMap.Server/Services/Notifications.cs` (extrair a conexão SMTP de `SendWithAsync` e criar `EmailSender.SendHtmlAsync(SmtpOptions opt, string recipients, string subject, string html, string text, CancellationToken ct)`; `SendWithAsync` passa a usá-lo), `src/NetMap.Server/Program.cs` (`AddHostedService<SlaMonthlyReporter>`)
- Test: `tests/NetMap.Tests/Server/SlaReportTests.cs`

**Interfaces:**
- Consumes: Task 5 (`SlaReport`, `SlaReportBuilder`).
- Produces:
  - `static class SlaReportEmail { (string Subject, string Html, string Text) Render(SlaReport r, byte[]? logo /* ignorado nesta versão */) }` — assunto `SLA da TI · {período por extenso}` (ex.: `novembro de 2026`), HTML inline-style (tabelas, sem CSS externo): % no prazo (geral, TI, Operadora), incidentes no prazo/fora, tempo médio, disponibilidade, últimos meses, maiores atrasos (até 5), aviso de horas sem monitoramento quando > 0, link `App:PublicUrl` + `/sla` se configurado.
  - `static class SlaMonthlySchedule { bool IsDue(DateTimeOffset nowUtc, string timeZoneId, string? lastReportMonth, out string monthToSend) }` — devido quando, no fuso, é dia 1º às 08:00 ou depois **ou** qualquer dia do mês corrente após o 1º em que o mês anterior ainda não foi enviado; `monthToSend` = mês anterior `yyyy-MM`.
  - `SlaMonthlyReporter` (a cada 15 min): para cada empresa com `ReportEnabled` e destinatários, se `IsDue` → monta, envia, grava `LastReportMonth` só após sucesso; erro = log e tenta no próximo ciclo.
- [ ] **Step 1: Tests:**
  - `Email_renders_percent_and_portuguese_period`: contém `92%`, `novembro de 2026`, `Operadora`.
  - `Email_escapes_html_in_names`: filial `<script>x</script>` aparece como `&lt;script&gt;`.
  - `Email_empty_report_says_no_incidents`: contém `Nenhum incidente no período`.
  - `Schedule_due_on_first_after_8am_once`: 01/12 07:59 Fortaleza → false; 08:00 → true (`2026-11`); com `lastReportMonth = "2026-11"` → false; 05/12 sem envio → true.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement.** **Step 4: Run** `dotnet test` → PASS.
- [ ] **Step 5: Commit** `feat(sla): relatório mensal por e-mail`.

### Task 7: Telas (SLA, configurações, operadora da filial, TV)

**Files:**
- Create: `web/src/pages/SlaPage.tsx`, `web/src/pages/SlaSettingsPage.tsx`, `web/src/styles/sla.css` (inclui `@media print`)
- Modify: `web/src/App.tsx` (rotas `/sla` com `RequireAuth` apenas; `/configuracoes/sla` com `RequireAdmin`), `web/src/components/AdminLayout.tsx` (NAV: `{ to: '/sla', label: 'SLA', icon: 'clock', viewer: true }` após Servidores; sub `{ to: '/configuracoes/sla', label: 'SLA', icon: 'clock', sub: true }`), `web/src/api/types.ts` + `web/src/api/index.ts` (tipos espelhando a Task 5; `api.sla.report(from,to)`, `settings()`, `saveSettings()`, `send(from,to)`), `web/src/pages/SitesPage.tsx` (campo "Operadora do link"), `src/NetMap.Server/Services/Dashboard.cs` + `web/src/components/dashboard/*` (quando `ShowOnTv`, `DashboardSnapshot.Sla` opcional = abertos com prazo; caixa "SLA · prazos" igual ao protótipo)
- Test: `npm run build` (type-check) + capturas Playwright para o usuário aprovar.

**Interfaces:**
- Consumes: rotas e DTOs da Task 5; `DashboardSnapshot` ganha `IReadOnlyList<SlaIncidentRow>? Sla` (opcional, null quando desligado).
- Visual: seguir o protótipo aprovado (https://claude.ai/artifact/83Z1jK6up8ittorN53Qnxi) e o estilo atual (Apple claro). Abas **Resumo · Incidentes · Filiais · Operadoras**; seletor de período no topo (Este mês, Mês passado, Últimos 90 dias, Personalizado de/até; padrão Este mês); botão **Versão para imprimir** (`window.print()`); aviso "SLA medido desde dd/mm/aaaa"; % nulo mostra "—". Impressão: A4, sem menu/abas, logotipo e nome da empresa, todas as seções em sequência. Configurações: campos da `SlaSettingsDto`, botão **Enviar agora** (período escolhido) com mensagem de resultado.
- [ ] **Step 1:** Implementar as telas. **Step 2:** `cd web && npm run build` → sem erros.
- [ ] **Step 3:** Capturas (modo demonstração): `/sla` nas 4 abas, impressão (`page.emulateMedia({ media: 'print' })`), `/configuracoes/sla`, TV com o quadro ligado.
- [ ] **Step 4: Commit** `feat(sla): telas de SLA, configurações e quadro na TV`.

### Task 8: Demonstração e documentação

**Files:**
- Modify: `src/NetMap.Server/Services/Seeder.cs` (demo: `LinkProvider` nas filiais — "Operadora A"/"Operadora B"/"Operadora C"; incidentes históricos dos últimos 3 meses com mistura no prazo/fora; configuração com `ShowOnTv=false`)
- Modify: `docs/api-contract.md` (seção SLA: rotas, DTOs, `Site.linkProvider`, `DashboardSnapshot.sla`), `docs/superpowers/specs/2026-11-30-netmap-monitoramento-design.md` (seção de atualização 03/12: SLA), `README.md` (linha "SLA" na tabela de recursos), `CLAUDE.md` (mapa: `SlaRules`, `SlaTracker`, `SlaReport*`, `SlaMonthlyReporter`)
- Create: `docs/instalacao/10-sla.md` (pt-BR, usuário final: o que é, metas, como a culpa é separada, período, imprimir, relatório mensal, perguntas comuns)
- [ ] **Step 1:** Implementar o seed e a documentação. **Step 2:** `dotnet test` e `npm run build` → PASS; subir o modo demo e conferir `/sla` com dados.
- [ ] **Step 3: Commit** `docs(sla): guia, contrato da API e dados de demonstração`.

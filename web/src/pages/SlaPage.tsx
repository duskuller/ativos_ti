// SLA: prazos de atendimento dos incidentes e disponibilidade das filiais/operadoras, por período.
// Abas Resumo · Incidentes · Filiais · Operadoras; na impressão aparecem todas em sequência (ver styles/sla.css).
import { useMemo, useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { api, type SlaIncidentRow, type SlaMonthRow, type SlaProviderRow, type SlaReport } from '../api';
import { useAuth } from '../auth';
import { Icon } from '../components/Icon';
import { ExportMenu } from '../components/ExportMenu';
import { DeadlineClock } from '../components/sla/DeadlineClock';
import { Gauge } from '../components/sla/Gauge';
import { EmptyState, ErrorBox, Loading, PageHeader } from '../components/ui';
import { BrandMark, useBranding } from '../lib/branding';
import { fmtDateTime } from '../lib/format';
import { fmtHours, LINK_ROLE_LABELS } from '../lib/labels';
import {
  AVAIL_SCALE_MIN, CAUSE_LABELS, DEFAULT_ON_TIME_TARGET, LEVEL_CLASS, LEVEL_LABELS, ON_TIME_SCALE_MIN, OUTCOME_LABELS, PERIODS,
  availTone, clockZone, deadlineUsed, dueText, fmtDay, fmtMinutes, fmtMonth, fmtPct, fmtTarget, fmtUsed, isoDate, onTimePercent,
  periodLabel, periodRange, type PeriodKey,
} from '../lib/sla';
import { exportSheets } from '../lib/exportFile';
import { slaSheets, type SlaSheetKey } from '../lib/slaExport';
import { useAsync } from '../lib/useAsync';
import { useNow } from '../lib/useNow';
import '../styles/sla.css';

type Tab = 'resumo' | 'incidentes' | 'filiais' | 'operadoras';
const TABS: { key: Tab; label: string }[] = [
  { key: 'resumo', label: 'Resumo' },
  { key: 'incidentes', label: 'Incidentes' },
  { key: 'filiais', label: 'Filiais' },
  { key: 'operadoras', label: 'Operadoras' },
];

const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

export function SlaPage() {
  const { me } = useAuth();
  const isAdmin = me?.role === 'Admin';
  const [tab, setTab] = useState<Tab>('resumo');
  const [period, setPeriod] = useState<PeriodKey>('mes');
  const today = isoDate(new Date());
  const [custom, setCustom] = useState(() => periodRange('mes'));

  const range = period === 'custom' ? custom : periodRange(period);
  const invalid = !range.from || !range.to ? 'Informe as duas datas do período.'
    : range.from > range.to ? 'A data inicial é depois da data final.'
    : range.from > today ? 'A data inicial é no futuro.' : null;

  const { data, error, loading, reload } = useAsync(
    () => (invalid ? Promise.reject(new Error(invalid)) : api.sla.report(range.from, range.to)),
    [range.from, range.to, invalid],
  );
  const report = data && data.from === range.from && data.to === range.to ? data : null;
  // Instante em que o relatório chegou: base dos relógios do prazo entre uma carga e outra.
  const fetchedAt = useMemo(() => Date.now(), [report]); // eslint-disable-line react-hooks/exhaustive-deps
  const label = periodLabel(range.from, range.to);
  const fileBase = `sla-${range.from}-a-${range.to}`;
  const exportCsv = (key: SlaSheetKey) => report && exportSheets(`${fileBase}-${key}`, [slaSheets(report, label)[key]], 'csv', false);

  return (
    <div className="page sla-page">
      <PrintHeader report={report} label={label} />
      <PageHeader
        title="SLA"
        subtitle={<>Prazos de atendimento dos incidentes e disponibilidade das filiais · <b>{label}</b></>}
        actions={<>
          {isAdmin && <Link to="/configuracoes/sla" className="btn btn-secondary"><Icon name="settings" size={15} /> Metas</Link>}
          <ExportMenu disabled={!report} options={[
            { label: 'Excel (.xlsx)', hint: 'Resumo, incidentes, filiais, operadoras e quedas de link (uma aba cada)', run: () => {
              if (!report) return;
              const s = slaSheets(report, label);
              exportSheets(fileBase, [s.resumo, s.incidentes, s.abertos, s.filiais, s.operadoras, s.quedas], 'xlsx', false);
            } },
            { label: 'CSV — Incidentes do período', run: () => exportCsv('incidentes') },
            { label: 'CSV — Disponibilidade das filiais', run: () => exportCsv('filiais') },
            { label: 'CSV — Operadoras', run: () => exportCsv('operadoras') },
            { label: 'CSV — Quedas de link', hint: 'Para cobrar a operadora', run: () => exportCsv('quedas') },
          ]} />
          <button className="btn btn-secondary" onClick={() => window.print()} disabled={!report}><Icon name="printer" size={15} /> Versão para imprimir</button>
        </>}
      />

      <div className="sla-toolbar">
        <div className="segmented" role="group" aria-label="Período">
          {PERIODS.map((p) => (
            <button key={p.key} className={p.key === period ? 'active' : ''} aria-pressed={p.key === period} onClick={() => {
              if (p.key === 'custom' && period !== 'custom') setCustom(range);
              setPeriod(p.key);
            }}>{p.label}</button>
          ))}
        </div>
        {period === 'custom' && (
          <div className="sla-dates">
            <label>de <input type="date" value={custom.from} max={today} onChange={(e) => setCustom((c) => ({ ...c, from: e.target.value }))} /></label>
            <label>até <input type="date" value={custom.to} max={today} onChange={(e) => setCustom((c) => ({ ...c, to: e.target.value }))} /></label>
          </div>
        )}
        {report && (
          <span className="sla-since" title="Quedas anteriores a esta data não entram no % no prazo (a disponibilidade continua sendo calculada).">
            <Icon name="info" size={14} /> SLA medido desde {fmtDay(report.measuredSince)}
          </span>
        )}
      </div>

      {error && <ErrorBox error={error} onRetry={invalid ? undefined : reload} />}
      {loading && !report && !error && <Loading />}
      {report && (
        <>
          {report.unmonitoredHours > 0 && (
            <div className="alert alert-warn" role="status"><Icon name="alert" size={16} />
              <span><b>Monitoramento parado por {fmtMinutes(report.unmonitoredHours * 60)} neste período.</b> Esse tempo não conta no prazo dos
                incidentes nem na disponibilidade (os números abaixo valem só para o tempo monitorado).</span></div>
          )}

          <div className="segmented sla-tabs" role="tablist" aria-label="Seções do SLA">
            {TABS.map((t) => (
              <button key={t.key} role="tab" id={`sla-tab-${t.key}`} aria-controls={`sla-sec-${t.key}`} aria-selected={tab === t.key}
                className={tab === t.key ? 'active' : ''} onClick={() => setTab(t.key)}>
                {t.label}
                {t.key === 'incidentes' && report.totals.openCount > 0 && <span className={`sla-tab-count${report.totals.openLate > 0 ? ' late' : ''}`}>{report.totals.openCount}</span>}
              </button>
            ))}
          </div>

          <Section tab="resumo" active={tab} title="Resumo"><Summary r={report} label={label} /></Section>
          <Section tab="incidentes" active={tab} title="Incidentes"><Incidents r={report} fetchedAt={fetchedAt} /></Section>
          <Section tab="filiais" active={tab} title="Filiais"><Sites r={report} /></Section>
          <Section tab="operadoras" active={tab} title="Operadoras"><Providers r={report} isAdmin={isAdmin} /></Section>
        </>
      )}
    </div>
  );
}

function Section({ tab, active, title, children }: { tab: Tab; active: Tab; title: string; children: ReactNode }) {
  return (
    <section id={`sla-sec-${tab}`} role="tabpanel" aria-labelledby={`sla-tab-${tab}`} className={`sla-section${tab === active ? ' is-active' : ''}`}>
      <h2 className="sla-print-title">{title}</h2>
      {children}
    </section>
  );
}

/** Cabeçalho que só aparece na impressão: logotipo, empresa e período. */
function PrintHeader({ report, label }: { report: SlaReport | null; label: string }) {
  const { name } = useBranding();
  return (
    <header className="sla-print-head" aria-hidden>
      <BrandMark size={40} />
      <div>
        <div className="sla-print-company">{name || report?.tenantName || 'Ativos TI'}</div>
        <div className="sla-print-sub">Relatório de SLA · {label}</div>
      </div>
      <div className="sla-print-meta">
        Gerado em {fmtDateTime(new Date().toISOString())}
        {report && <><br />SLA medido desde {fmtDay(report.measuredSince)}</>}
      </div>
    </header>
  );
}

// ---------------- Resumo ----------------
function Kpi({ label, value, tone, children }: { label: string; value: string; tone?: string; children?: ReactNode }) {
  return (
    <div className="sla-kpi">
      <div className="sla-kpi-l">{label}</div>
      <div className={`sla-kpi-n${tone ? ` tone-text-${tone}` : ''}`}>{value}</div>
      {children && <div className="sla-kpi-d">{children}</div>}
    </div>
  );
}

function Summary({ r, label }: { r: SlaReport; label: string }) {
  const t = r.totals;
  const decided = t.onTime + t.late;
  const target = r.targets.availabilityTargetPercent;
  const onTarget = r.targets.onTimeTargetPercent ?? DEFAULT_ON_TIME_TARGET;
  return (
    <>
      <div className="sla-gauges">
        <div className="sla-kpi">
          <Gauge label="No prazo · geral" value={t.onTimePercent} target={onTarget} scaleMin={ON_TIME_SCALE_MIN}>
            {decided > 0 ? <>{t.onTime} de {plural(decided, 'incidente', 'incidentes')}</> : 'nenhum incidente encerrado ou vencido'}
          </Gauge>
        </div>
        <div className="sla-kpi">
          <Gauge label="No prazo · TI" value={t.tiPercent} target={onTarget} scaleMin={ON_TIME_SCALE_MIN}>equipamentos e servidores</Gauge>
        </div>
        <div className="sla-kpi">
          <Gauge label="No prazo · Operadora" value={t.operadoraPercent} target={onTarget} scaleMin={ON_TIME_SCALE_MIN}>quedas de link das filiais</Gauge>
        </div>
        <div className="sla-kpi">
          <Gauge label="Disponibilidade geral" value={t.availabilityPercent} target={target} scaleMin={AVAIL_SCALE_MIN} digits={2}>
            meta {fmtPct(target, 2)} por filial
          </Gauge>
        </div>
      </div>
      <div className="sla-legend">
        <span><i className="tone-bg-ok" />dentro da meta</span>
        <span><i className="tone-bg-warn" />até 10 pontos abaixo</span>
        <span><i className="tone-bg-down" />mais de 10 pontos abaixo</span>
        <span>▲ meta: {fmtPct(onTarget)} no prazo · {fmtPct(target, 2)} de disponibilidade</span>
      </div>

      <div className="sla-kpis">
        <Kpi label="Incidentes no período" value={String(decided)}>
          {t.openCount > 0
            ? <>{plural(t.openCount, 'aberto agora', 'abertos agora')}{t.openLate > 0 && <> · <span className="tone-text-down">{plural(t.openLate, 'vencido', 'vencidos')}</span></>}</>
            : 'nenhum aberto agora'}
        </Kpi>
        <Kpi label="Tempo médio de solução" value={fmtMinutes(t.avgResolutionMinutes)}>
          prazos: {fmtTarget(r.targets.criticalMinutes)} · {fmtTarget(r.targets.highMinutes)} · {fmtTarget(r.targets.warningMinutes)}
        </Kpi>
      </div>

      <div className="sla-grid2">
        <div className="panel sla-card">
          <h3 className="sla-h">No prazo, mês a mês</h3>
          <p className="sla-hint">% dos incidentes resolvidos dentro do prazo. Só os meses desde o início da medição.</p>
          <MonthChart months={r.months} />
        </div>
        <div className="panel sla-card">
          <h3 className="sla-h">Incidentes por nível</h3>
          <p className="sla-hint">Contados em {label}. O prazo de cada incidente é o que valia quando ele começou.</p>
          <div className="table-scroll">
            <table className="table sla-table">
              <thead><tr><th>Nível</th><th>Prazo atual</th><th className="num">No prazo</th><th className="num">Fora</th><th className="num">%</th></tr></thead>
              <tbody>
                {r.byLevel.map((l) => (
                  <tr key={l.level}>
                    <td><LevelTag level={l.level} /></td>
                    <td>{fmtTarget(l.targetMinutes)}</td>
                    <td className="num">{l.onTime}</td>
                    <td className={`num${l.late > 0 ? ' tone-text-down strong' : ''}`}>{l.late}</td>
                    <td className="num">{fmtPct(onTimePercent(l.onTime, l.late))}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <p className="sla-foot">
            Contagem: {r.targets.businessHoursOnly
              ? <>só no horário comercial ({r.targets.businessStart}–{r.targets.businessEnd}, {daysLabel(r.targets.businessDays)})</>
              : '24 horas, todos os dias'}.
          </p>
        </div>
      </div>
    </>
  );
}

const DAY_SHORT = ['dom', 'seg', 'ter', 'qua', 'qui', 'sex', 'sáb'];
function daysLabel(days: number[]): string {
  const s = [...days].sort((a, b) => ((a + 6) % 7) - ((b + 6) % 7)); // segunda primeiro
  const key = s.join(',');
  if (key === '1,2,3,4,5') return 'seg–sex';
  if (key === '1,2,3,4,5,6') return 'seg–sáb';
  if (s.length === 7) return 'todos os dias';
  return s.map((d) => DAY_SHORT[d]).join(', ');
}

/** Barras verticais 0–100% (uma série, uma cor); mês sem dado aparece tracejado com "—". */
function MonthChart({ months }: { months: SlaMonthRow[] }) {
  if (months.length === 0) return <div className="muted">Sem meses medidos ainda.</div>;
  return (
    <div className="sla-chart" role="img" aria-label={months.map((m) => `${fmtMonth(m.month, true)}: ${fmtPct(m.onTimePercent)}`).join('; ')}>
      <div className="sla-chart-grid" aria-hidden><span data-v="100%" /><span data-v="50%" /><span data-v="0%" /></div>
      <div className="sla-chart-bars">
        {months.map((m) => (
          <div key={m.month} className="sla-chart-col" title={`${fmtMonth(m.month, true)}: ${m.onTimePercent == null ? 'sem incidentes' : fmtPct(m.onTimePercent)}`}>
            <div className="sla-chart-plot">
              <div className={`sla-chart-bar${m.onTimePercent == null ? ' empty' : ''}`} style={{ height: `${m.onTimePercent == null ? 0 : Math.max(1.5, m.onTimePercent)}%` }}>
                <span className="sla-chart-v">{fmtPct(m.onTimePercent)}</span>
              </div>
            </div>
            <span className="sla-chart-x">{fmtMonth(m.month)}</span>
          </div>
        ))}
      </div>
    </div>
  );
}

function LevelTag({ level }: { level: SlaIncidentRow['level'] }) {
  return <span className={`sev ${LEVEL_CLASS[level]}`}>{LEVEL_LABELS[level].toUpperCase()}</span>;
}

// ---------------- Incidentes ----------------
type IncFilter = 'todos' | 'fora' | 'no-prazo';

function Incidents({ r, fetchedAt }: { r: SlaReport; fetchedAt: number }) {
  const now = useNow(30_000);
  const [filter, setFilter] = useState<IncFilter>('todos');
  const lateCount = r.incidents.filter((i) => i.outcome === 'Late' || i.outcome === 'OpenLate').length;
  const list = r.incidents.filter((i) => filter === 'todos'
    || (filter === 'fora' ? i.outcome === 'Late' || i.outcome === 'OpenLate' : i.outcome === 'OnTime'));
  return (
    <>
      <div className="panel sla-card">
        <h3 className="sla-h">Abertos agora <span className="muted">· {r.open.length}</span></h3>
        <p className="sla-hint">O cronômetro começa quando o equipamento cai e para quando ele volta. Tempo sem monitoramento não conta.</p>
        {r.open.length === 0
          ? <EmptyState icon="checkCircle" title="Nenhum incidente aberto agora" />
          : <div className="sla-open">{r.open.map((i) => <OpenRow key={i.id} i={i} now={now} fetchedAt={fetchedAt} />)}</div>}
      </div>

      <div className="panel sla-card">
        <div className="sla-card-head">
          <div>
            <h3 className="sla-h">Incidentes do período <span className="muted">· {r.incidents.length}</span></h3>
            <p className="sla-hint">No prazo contam no período em que foram resolvidos; fora do prazo, no período em que o prazo venceu.</p>
          </div>
          {r.incidents.length > 0 && (
            <div className="segmented sla-no-print" role="group" aria-label="Filtro">
              <button className={filter === 'todos' ? 'active' : ''} aria-pressed={filter === 'todos'} onClick={() => setFilter('todos')}>Todos</button>
              <button className={filter === 'fora' ? 'active' : ''} aria-pressed={filter === 'fora'} onClick={() => setFilter('fora')}>Fora do prazo ({lateCount})</button>
              <button className={filter === 'no-prazo' ? 'active' : ''} aria-pressed={filter === 'no-prazo'} onClick={() => setFilter('no-prazo')}>No prazo ({r.incidents.length - lateCount})</button>
            </div>
          )}
        </div>
        {r.incidents.length === 0 ? (
          <EmptyState icon="checkCircle" title="Nenhum incidente no período" />
        ) : (
          <div className="table-scroll">
            <table className="table sla-table cards-sm">
              <thead>
                <tr><th>Nível</th><th>Filial</th><th>Equipamento</th><th>Causa</th><th>Início</th><th>Fim</th><th className="num">Duração</th><th className="num">Tempo no prazo</th><th>Resultado</th></tr>
              </thead>
              <tbody>
                {/* Na impressão sai a lista completa, sem o filtro da tela. */}
                {r.incidents.map((i) => (
                  <tr key={i.id} className={list.includes(i) ? undefined : 'sla-filtered'}>
                    <td><LevelTag level={i.level} /></td>
                    <td data-label="Filial">{i.siteName}</td>
                    <td data-label="Equipamento" className="strong">{i.deviceName}</td>
                    <td data-label="Causa">{CAUSE_LABELS[i.cause]}</td>
                    <td data-label="Início">{fmtDateTime(i.startedAt)}</td>
                    <td data-label="Fim">{i.endedAt ? fmtDateTime(i.endedAt) : <span className="tone-text-down strong">em aberto</span>}</td>
                    <td data-label="Duração" className="num">{fmtMinutes(((i.endedAt ? new Date(i.endedAt).getTime() : now) - new Date(i.startedAt).getTime()) / 60000)}</td>
                    <td data-label="Tempo no prazo" className="num">{fmtMinutes(i.countedMinutes)}</td>
                    <td><OutcomePill i={i} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </>
  );
}

function OutcomePill({ i }: { i: SlaIncidentRow }) {
  const tone = i.outcome === 'OnTime' ? 'ok' : i.outcome === 'OpenOnTime' ? 'warn' : 'down';
  return <span className={`sla-pill p-${tone}`}>{OUTCOME_LABELS[i.outcome]}</span>;
}

const ZONE_TONE = { ok: 'ok', warn: 'warn', bad: 'down' } as const;

function OpenRow({ i, now, fetchedAt }: { i: SlaIncidentRow; now: number; fetchedAt: number }) {
  const due = dueText(i.dueAt, now);
  const used = deadlineUsed(i, now, fetchedAt);
  const late = i.outcome === 'OpenLate' || due.late;
  const tone = used != null ? ZONE_TONE[clockZone(used)] : late ? 'down' : 'unknown';
  const turn = i.targetMinutes ?? (i.remainingMinutes != null ? i.countedMinutes + i.remainingMinutes : null);
  return (
    <div className="sla-inc">
      <DeadlineClock used={used} className="sla-inc-dial" />
      <div className="minw0">
        <div className="sla-inc-tags"><LevelTag level={i.level} /><span className="sla-chip">{CAUSE_LABELS[i.cause]}</span></div>
        <div className="sla-inc-t">{i.deviceName}</div>
        <div className="sla-inc-m">
          {i.siteName} · caiu {fmtDateTime(i.startedAt)}{turn != null && turn > 0 && <> · prazo {fmtTarget(Math.round(turn))}</>}
          {i.dueAt && <> · {late ? 'venceu' : 'vence'} {fmtDateTime(i.dueAt)}</>}
        </div>
      </div>
      <div className="sla-inc-right">
        <div className={`sla-inc-clock tone-text-${tone}`}>{due.text}</div>
        {used != null && <div className="sla-inc-cl">{fmtUsed(used)}</div>}
      </div>
    </div>
  );
}

// ---------------- Filiais ----------------
function Sites({ r }: { r: SlaReport }) {
  if (r.sites.length === 0) {
    return (
      <EmptyState icon="building" title="Nenhuma filial com link marcado">
        A disponibilidade é medida pelos links de cada filial. Marque "Link da filial" no cadastro do equipamento.
      </EmptyState>
    );
  }
  const target = r.targets.availabilityTargetPercent;
  const allowed = r.sites[0].allowedMinutes;
  const sorted = [...r.sites].sort((a, b) => (a.availabilityPercent ?? 101) - (b.availabilityPercent ?? 101) || a.siteName.localeCompare(b.siteName, 'pt-BR'));
  const below = r.sites.filter((s) => availTone(s.availabilityPercent, s.targetPercent) === 'down').length;
  return (
    <div className="panel sla-card">
      <h3 className="sla-h">Disponibilidade por filial</h3>
      <p className="sla-hint">
        Com meta de {fmtPct(target, 2)}, cada filial pode ficar até <b>{fmtMinutes(allowed)}</b> com o link fora neste período.
        A barra mostra quanto dessa queda permitida já foi usado.{below > 0 && <> <span className="tone-text-down strong">{plural(below, 'filial abaixo', 'filiais abaixo')} da meta.</span></>}
      </p>
      <div className="table-scroll">
        <table className="table sla-table cards-sm">
          <thead><tr><th>Filial</th><th>Operadora</th><th className="num">Disponibilidade</th><th className="num">Link fora</th><th className="sla-col-budget">Queda permitida</th></tr></thead>
          <tbody>
            {sorted.map((s) => {
              const tone = availTone(s.availabilityPercent, s.targetPercent);
              const used = s.allowedMinutes > 0 ? Math.min(100, (s.downMinutes / s.allowedMinutes) * 100) : s.downMinutes > 0 ? 100 : 0;
              const left = s.allowedMinutes - s.downMinutes;
              const barTone = left < 0 ? 'down' : used >= 75 ? 'warn' : 'ok';
              return (
                <tr key={s.siteId}>
                  <td data-label="Filial" className="strong">{s.siteName}</td>
                  <td data-label="Operadora">{s.provider ?? <span className="muted">—</span>}</td>
                  <td data-label="Disponibilidade" className={`num strong tone-text-${tone}`}>{fmtPct(s.availabilityPercent, 2)}</td>
                  <td data-label="Link fora" className="num">{s.availabilityPercent != null && s.downMinutes > 0 ? fmtMinutes(s.downMinutes) : '—'}</td>
                  <td data-label="Queda permitida" className="sla-col-budget">
                    {/* Sem disponibilidade medida (ex.: agente nunca conectou) não há como afirmar meta cumprida/perdida. */}
                    {s.availabilityPercent == null ? <span className="muted">sem dados</span> : <div className="sla-budget">
                      <div className="pbar"><div className={`pbar-fill tone-bg-${barTone}`} style={{ width: `${used}%` }} /></div>
                      <span className="sla-budget-v">{left >= 0 ? <>restam <b className={`tone-text-${barTone}`}>{fmtMinutes(left)}</b></> : <b className="tone-text-down">meta perdida</b>}</span>
                    </div>}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </div>
  );
}

// ---------------- Operadoras ----------------
function Providers({ r, isAdmin }: { r: SlaReport; isAdmin: boolean }) {
  const target = r.targets.availabilityTargetPercent;
  const linkIncidents = r.incidents.filter((i) => i.cause === 'Operadora');
  if (r.providers.length === 0) {
    return (
      <EmptyState icon="network" title="Nenhuma operadora informada"
        action={isAdmin ? <Link to="/configuracoes/operadoras" className="btn btn-secondary"><Icon name="wifi" size={15} /> Ir para Operadoras</Link> : undefined}>
        Cadastre as operadoras em Configurações → Operadoras e marque os links no cadastro dos equipamentos.
      </EmptyState>
    );
  }
  return (
    <>
      <div className="sla-providers">
        {r.providers.map((p) => {
          const tone = availTone(p.availabilityPercent, target);
          return (
            <div key={p.providerId ?? p.provider} className="panel sla-card sla-provider">
              <h3 className="sla-provider-name">{p.provider}</h3>
              <ProviderContact p={p} />
              <div className={`sla-provider-big tone-text-${tone}`}>{fmtPct(p.availabilityPercent, 2)}</div>
              <div className="sla-hint">
                meta {fmtPct(target, 2)} · {p.availabilityPercent == null ? 'sem dados' : tone === 'ok' ? 'dentro da meta' : <b className="tone-text-down">abaixo da meta</b>}
              </div>
              <div className="sla-kv"><span>Filiais</span><b>{p.sites}</b></div>
              {p.links != null && p.links > 0 && <div className="sla-kv"><span>Links</span><b>{p.links}</b></div>}
              <div className="sla-kv"><span>Quedas no período</span><b>{p.outages}</b></div>
              <div className="sla-kv"><span>Tempo médio de reparo</span><b>{fmtMinutes(p.avgRepairMinutes)}</b></div>
              <div className="sla-kv"><span>Reparos fora do prazo</span><b className={p.late > 0 ? 'tone-text-down' : undefined}>{p.late}</b></div>
            </div>
          );
        })}
      </div>

      <div className="panel sla-card">
        <h3 className="sla-h">Quedas de link para cobrar a operadora</h3>
        <p className="sla-hint">Incidentes de link das filiais contados no período, com início, fim e duração. Use a <b>Versão para imprimir</b> para anexar ao pedido de desconto.</p>
        {linkIncidents.length === 0 ? (
          <EmptyState icon="checkCircle" title="Nenhuma queda de link no período" />
        ) : (
          <div className="table-scroll">
            <table className="table sla-table cards-sm">
              <thead><tr><th>Filial</th><th>Operadora</th><th>Circuito</th><th>Papel</th><th>Caiu</th><th>Voltou</th><th className="num">Duração</th><th>Prazo</th></tr></thead>
              <tbody>
                {linkIncidents.map((i) => (
                  <tr key={i.id}>
                    <td data-label="Filial" className="strong">{i.siteName}</td>
                    <td data-label="Operadora">{i.provider ?? <span className="muted">—</span>}</td>
                    <td data-label="Circuito" className={i.circuitId ? 'mono' : undefined}>{i.circuitId ?? <span className="muted">—</span>}</td>
                    <td data-label="Papel">{i.linkRole ? LINK_ROLE_LABELS[i.linkRole] : <span className="muted">—</span>}</td>
                    <td data-label="Caiu">{fmtDateTime(i.startedAt)}</td>
                    <td data-label="Voltou">{i.endedAt ? fmtDateTime(i.endedAt) : <span className="tone-text-down strong">ainda fora</span>}</td>
                    <td data-label="Duração" className="num">{fmtMinutes(((i.endedAt ? new Date(i.endedAt).getTime() : Date.now()) - new Date(i.startedAt).getTime()) / 60000)}</td>
                    <td><OutcomePill i={i} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </>
  );
}

/** Contato e contrato da operadora (só as cadastradas têm esses dados). */
function ProviderContact({ p }: { p: SlaProviderRow }) {
  const rows: { label: string; value: ReactNode }[] = [];
  if (p.supportPhone) rows.push({ label: 'Telefone', value: <a href={`tel:${p.supportPhone.replace(/[^\d+]/g, '')}`}>{p.supportPhone}</a> });
  if (p.supportEmail) rows.push({ label: 'E-mail', value: <a href={`mailto:${p.supportEmail}`}>{p.supportEmail}</a> });
  if (p.contractNumber) rows.push({ label: 'Contrato', value: `Contrato ${p.contractNumber}` });
  if (p.contractRepairHours != null) rows.push({ label: 'Prazo do contrato', value: `prazo do contrato: ${fmtHours(p.contractRepairHours)}` });
  if (rows.length === 0) return null;
  return (
    <div className="sla-provider-contact">
      {rows.map((r) => <div key={r.label} className="sla-contact-row"><span className="sr-only">{r.label}: </span>{r.value}</div>)}
    </div>
  );
}

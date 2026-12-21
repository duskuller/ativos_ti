// Menu Relatórios (admin): computadores, rede (firmware/reinicialização), equipamentos, links e ocorrências — com filtros, Excel/CSV e impressão.
import { useEffect, useMemo, useState, type ReactNode } from 'react';
import {
  api, errorMessage, type ComputerReportRow, type FirmwareBaseline, type FirmwareCheck, type NetworkReportRow, type DeviceReportRow, type DiskInfo, type HardwareInfo, type DeviceStatus, type LinkReportRow, type OutageReportRow,
} from '../api';
import { ExportMenu } from '../components/ExportMenu';
import { Icon } from '../components/Icon';
import { StatusBadge } from '../components/StatusBadge';
import { Drawer, EmptyState, ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { exportSheets, yesNo, type Sheet } from '../lib/exportFile';
import { fmtDateTime } from '../lib/format';
import { CATEGORY_LABELS, DEVICE_STATUS_LABELS, LINK_ROLE_LABELS } from '../lib/labels';
import { fmtMinutes, fmtPct, isoDate, PERIODS, periodLabel, periodRange, type PeriodKey } from '../lib/sla';
import { useAsync } from '../lib/useAsync';
import { WifiPeak } from '../components/wifi/WifiPeakReport';
import type { WifiReport } from '../api/types';
import '../styles/reports.css';

type Tab = 'computadores' | 'rede' | 'equipamentos' | 'links' | 'ocorrencias' | 'wifi';
const TABS: { key: Tab; label: string; icon: 'server' | 'cpu' | 'wifi' | 'history' | 'network' }[] = [
  { key: 'computadores', label: 'Computadores', icon: 'server' },
  { key: 'rede', label: 'Rede', icon: 'network' },
  { key: 'equipamentos', label: 'Equipamentos', icon: 'cpu' },
  { key: 'links', label: 'Links', icon: 'wifi' },
  { key: 'ocorrencias', label: 'Ocorrências', icon: 'history' },
  { key: 'wifi', label: 'Wi-Fi', icon: 'wifi' },
];

const fmtDay = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleDateString('pt-BR') : '—');
const days = (n: number | null | undefined) => (n == null ? '—' : n === 0 ? 'hoje' : n === 1 ? '1 dia' : `${n} dias`);
const statusText = (s: DeviceStatus | null | undefined, off?: boolean) => (s ? (off && s === 'Down' ? 'Desligado' : DEVICE_STATUS_LABELS[s]) : '—');
const availTone = (p: number | null) => (p == null ? 'muted' : p >= 99.5 ? 'tone-text-ok' : p >= 98 ? 'tone-text-warn' : 'tone-text-down');

export function ReportsPage() {
  const [tab, setTab] = useState<Tab>('computadores');
  const [site, setSite] = useState('');
  const [search, setSearch] = useState('');
  const [period, setPeriod] = useState<PeriodKey>('mes');
  const [custom, setCustom] = useState(() => periodRange('mes'));
  const today = isoDate(new Date());
  const range = period === 'custom' ? custom : periodRange(period);
  const invalid = !range.from || !range.to ? 'Informe as duas datas do período.'
    : range.from > range.to ? 'A data inicial é depois da data final.'
    : range.from > today ? 'A data inicial é no futuro.' : null;
  const needsPeriod = tab !== 'computadores' && tab !== 'rede';

  const computers = useAsync(() => api.reports.computers(), []);
  const network = useAsync(() => (tab === 'rede' ? api.reports.network() : Promise.resolve(null)), [tab]);
  // Guarda de qual aba veio o resultado: ao trocar de aba, o dado antigo não pode ser desenhado na aba nova.
  const periodAsync = useAsync<{ tab: Tab; report: unknown } | null>(() => {
    if (!needsPeriod) return Promise.resolve(null);
    if (invalid) return Promise.reject(new Error(invalid));
    const t = tab;
    const req: Promise<unknown> = t === 'equipamentos' ? api.reports.devices(range.from, range.to)
      : t === 'links' ? api.reports.links(range.from, range.to)
      : t === 'wifi' ? api.reports.wifi(range.from, range.to, site || undefined) : api.reports.outages(range.from, range.to);
    return req.then((report) => ({ tab: t, report }));
  }, [tab, range.from, range.to, invalid, tab === 'wifi' ? site : '']);
  const periodData = {
    ...periodAsync,
    data: periodAsync.data && periodAsync.data.tab === tab ? periodAsync.data.report : null,
  };

  const label = periodLabel(range.from, range.to);
  const sites = useMemo(() => {
    const all = new Set<string>();
    (computers.data ?? []).forEach((r) => r.siteName && all.add(r.siteName));
    (network.data ?? []).forEach((r) => r.siteName && all.add(r.siteName));
    const rows = (periodData.data as { rows?: { siteName: string }[] } | null)?.rows ?? [];
    rows.forEach((r) => r.siteName && all.add(r.siteName));
    ((periodData.data as { aps?: { siteName: string }[] } | null)?.aps ?? []).forEach((r) => r.siteName && all.add(r.siteName));
    if (site) all.add(site);
    return [...all].sort((a, b) => a.localeCompare(b, 'pt-BR'));
  }, [computers.data, network.data, periodData.data]);

  const match = (siteName: string | null, ...texts: (string | null | undefined)[]) =>
    (!site || siteName === site) && (!search.trim() || texts.some((t) => t?.toLowerCase().includes(search.trim().toLowerCase())));

  const [sheet, setSheet] = useState<Sheet | null>(null);
  const exportName = `relatorio-${tab}${needsPeriod ? `-${range.from}-a-${range.to}` : ''}`;
  const unmonitored = (periodData.data as { unmonitoredHours?: number } | null)?.unmonitoredHours ?? 0;

  return (
    <div className="page reports-page">
      <PageHeader title="Relatórios"
        subtitle="Computadores, rede, equipamentos, links e quedas — filtre, exporte para Excel ou imprima."
        actions={<>
          <ExportMenu disabled={!sheet || sheet.rows.length === 0} options={[
            { label: 'Excel (.xlsx)', hint: 'O que está na tela, com os filtros aplicados', run: () => sheet && exportSheets(exportName, [sheet], 'xlsx') },
            { label: 'CSV', hint: 'Para outros sistemas', run: () => sheet && exportSheets(exportName, [sheet], 'csv') },
          ]} />
          <button className="btn btn-secondary" onClick={() => window.print()}><Icon name="printer" size={15} /> Imprimir / PDF</button>
        </>} />

      <div className="segmented reports-tabs" role="tablist" aria-label="Relatórios">
        {TABS.map((t) => (
          <button key={t.key} role="tab" aria-selected={tab === t.key} className={tab === t.key ? 'active' : ''} onClick={() => setTab(t.key)}>
            <Icon name={t.icon} size={15} /> {t.label}
          </button>
        ))}
      </div>

      <div className="reports-toolbar">
        <select value={site} onChange={(e) => setSite(e.target.value)} aria-label="Filial">
          <option value="">Todas as filiais</option>
          {sites.map((s) => <option key={s} value={s}>{s}</option>)}
        </select>
        <div className="reports-search">
          <Icon name="search" size={15} />
          <input value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Buscar por nome, IP, usuário…" aria-label="Buscar" />
        </div>
        {needsPeriod && (
          <>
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
          </>
        )}
      </div>

      <div className="reports-print-head">
        <b>{TABS.find((t) => t.key === tab)!.label}</b>
        <span>{needsPeriod ? label : `Situação em ${fmtDateTime(new Date().toISOString())}`}{site ? ` · ${site}` : ''}</span>
      </div>

      {needsPeriod && unmonitored > 0 && (
        <div className="alert alert-warn" role="status"><Icon name="alert" size={16} />
          <span>Monitoramento parado por {fmtMinutes(unmonitored * 60)} neste período: esse tempo não conta na disponibilidade.</span></div>
      )}

      {tab === 'computadores' && (
        computers.error ? <ErrorBox error={computers.error} onRetry={computers.reload} />
          : !computers.data ? <Loading />
          : <Computers rows={computers.data.filter((r) => match(r.siteName, r.name, r.ip, r.lastLogonUser, r.currentUser, r.osLabel, r.sector))} onSheet={setSheet} />
      )}
      {tab === 'rede' && (
        network.error ? <ErrorBox error={network.error} onRetry={network.reload} />
          : !network.data ? <Loading />
          : <Network rows={network.data.filter((r) => match(r.siteName, r.name, r.ip, r.sector, r.model, r.firmware, r.description))}
              onSheet={setSheet} onChanged={network.reload} />
      )}
      {needsPeriod && (
        periodData.error ? <ErrorBox error={periodData.error} onRetry={invalid ? undefined : periodData.reload} />
          : periodData.loading || !periodData.data ? <Loading />
          : tab === 'equipamentos' ? <Devices rows={(periodData.data as { rows: DeviceReportRow[] }).rows.filter((r) => match(r.siteName, r.name, r.ip, r.sector))} onSheet={setSheet} />
          : tab === 'links' ? <Links rows={(periodData.data as { rows: LinkReportRow[] }).rows.filter((r) => match(r.siteName, r.name, r.ip, r.provider, r.circuitId))} onSheet={setSheet} />
          : tab === 'wifi' ? <WifiPeak report={periodData.data as WifiReport} filter={(r) => match(r.siteName, r.name, r.planName)} onSheet={setSheet} />
          : <Outages report={periodData.data as { rows: OutageReportRow[]; truncated: boolean }} filter={(r) => match(r.siteName, r.deviceName, r.reason)} onSheet={setSheet} />
      )}
    </div>
  );
}

// ------------------------------------------------------------------ peças comuns

function Kpi({ label, value, hint, tone, active, onClick }: {
  label: string; value: ReactNode; hint?: string; tone?: 'ok' | 'warn' | 'down'; active?: boolean; onClick?: () => void;
}) {
  const body = <><div className="kpi-label">{label}</div><div className={`kpi-value${tone ? ` tone-text-${tone}` : ''}`}>{value}</div>{hint && <div className="muted small">{hint}</div>}</>;
  return onClick
    ? <button className={`panel kpi-box kpi-filter${active ? ' active' : ''}`} onClick={onClick} aria-pressed={active}>{body}</button>
    : <div className="panel kpi-box">{body}</div>;
}

/** Entrega ao botão Exportar a planilha do que está na tela (com os filtros). */
function useSheet(onSheet: (s: Sheet) => void, build: () => Sheet, deps: unknown[]) {
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { onSheet(build()); }, deps);
}

function Empty({ children }: { children: ReactNode }) {
  return <EmptyState icon="info" title="Nada para mostrar">{children}</EmptyState>;
}

// ------------------------------------------------------------------ computadores

const fmtGb = (v: number | null | undefined) => v == null ? '—' : `${v.toLocaleString('pt-BR', { maximumFractionDigits: v < 10 ? 1 : 0 })} GB`;
const pct0 = (v: number | null | undefined) => v == null ? '—' : `${Math.round(v)}%`;
const onOff = (v: boolean | null | undefined) => v == null ? null : v ? 'Ligado' : 'Desligado';
function diskText(d: DiskInfo) {
  const used = d.sizeGb && d.freeGb != null ? Math.round((d.sizeGb - d.freeGb) / d.sizeGb * 100) : null;
  return `${d.drive} ${used == null ? '' : `${used}% usado, `}${fmtGb(d.freeGb)} livres de ${fmtGb(d.sizeGb)}`;
}
function hardwareLine(h: HardwareInfo) {
  return [[h.manufacturer, h.model].filter(Boolean).join(' '), h.memoryGb ? `${Math.round(h.memoryGb)} GB RAM` : null,
    h.serialNumber ? `S/N ${h.serialNumber}` : null].filter(Boolean).join(' · ');
}
function DiskBar({ used }: { used: number | null }) {
  const v = Math.max(0, Math.min(100, used ?? 0));
  const tone = v >= 90 ? 'down' : v >= 80 ? 'warn' : 'ok';
  return <div className="disk-bar" aria-hidden><span className={`tone-bg-${tone}`} style={{ width: `${v}%` }} /></div>;
}

type PcFilter = 'todos' | 'reiniciar30' | 'seguranca' | 'aguardando' | 'offline7' | 'semSuporte' | 'disco' | 'protecao' | 'semColetor';
const PC_FILTERS: Record<PcFilter, (r: ComputerReportRow) => boolean> = {
  todos: () => true,
  reiniciar30: (r) => (r.daysSinceBoot ?? 0) >= 30,
  seguranca: (r) => (r.security ?? 0) > 0,
  aguardando: (r) => r.rebootPending === true,
  offline7: (r) => (r.daysOffline ?? 0) >= 7,
  semSuporte: (r) => r.osUnsupported,
  disco: (r) => r.disksFull > 0,
  protecao: (r) => (r.protectionIssues?.length ?? 0) > 0,
  semColetor: (r) => r.collectedAt == null,
};

function Computers({ rows, onSheet }: { rows: ComputerReportRow[]; onSheet: (s: Sheet) => void }) {
  const [f, setF] = useState<PcFilter>('todos');
  const count = (k: PcFilter) => rows.filter(PC_FILTERS[k]).length;
  // Quem tem dados do coletor vem primeiro; os sem coletor (só monitorados) ficam no fim.
  const shown = rows.filter(PC_FILTERS[f])
    .sort((a, b) => Number(a.collectedAt == null) - Number(b.collectedAt == null) || a.name.localeCompare(b.name, 'pt-BR'));
  const toggle = (k: PcFilter) => setF((cur) => (cur === k ? 'todos' : k));
  useSheet(onSheet, () => ({
    name: 'Computadores',
    headers: ['Computador', 'Filial', 'Setor', 'IP', 'Cadastrado', 'Status', 'Último logon (usuário)', 'Último logon (data)', 'Logado agora',
      'Sistema operacional', 'Sem suporte da Microsoft', 'Última reinicialização', 'Dias sem reiniciar', 'Atualizações pendentes',
      'De segurança', 'Aguardando reiniciar', 'Última atualização instalada', 'Última vez ligado', 'Dias sem comunicar', 'Última coleta', 'Acesso remoto',
      'Discos', 'Disco mais cheio', '% usado', 'Livre (GB)', 'Antivírus', 'Problemas de proteção', 'Firewall', 'BitLocker',
      'Fabricante', 'Modelo', 'Nº de série', 'Memória (GB)', 'Processador', 'Windows instalado em'],
    rows: shown.map((r) => [r.name, r.siteName, r.sector, r.ip, yesNo(r.registered), statusText(r.status, r.mayBeOff), r.lastLogonUser,
      fmtDateTime(r.lastLogonAt), r.currentUser, r.osLabel, yesNo(r.osUnsupported), fmtDateTime(r.lastBootAt), r.daysSinceBoot,
      r.pending, r.security, r.rebootPending == null ? null : yesNo(r.rebootPending), fmtDay(r.lastUpdateInstalledAt),
      fmtDateTime(r.lastOnlineAt), r.daysOffline, fmtDateTime(r.collectedAt),
      r.remoteInstalled ? (r.remoteOnline ? 'Online' : 'Offline') : 'Não instalado',
      r.disks?.map(diskText).join(' · ') ?? null, r.fullestDrive, r.fullestUsedPercent, r.fullestFreeGb, r.antivirusName,
      r.protectionIssues?.join('; ') ?? null, onOff(r.firewallEnabled), onOff(r.bitLockerOn),
      r.hardware?.manufacturer ?? null, r.hardware?.model ?? null, r.hardware?.serialNumber ?? null, r.hardware?.memoryGb ?? null,
      r.hardware?.cpu ?? null, fmtDay(r.hardware?.osInstalledAt ?? null)]),
  }), [shown]);

  return (
    <>
      <div className="reports-kpis">
        <Kpi label="Computadores" value={rows.length} hint="desktops, notebooks e servidores" active={f === 'todos'} onClick={() => setF('todos')} />
        <Kpi label="Sem reiniciar há 30+ dias" value={count('reiniciar30')} tone={count('reiniciar30') ? 'warn' : undefined} active={f === 'reiniciar30'} onClick={() => toggle('reiniciar30')} />
        <Kpi label="Atualização de segurança" value={count('seguranca')} tone={count('seguranca') ? 'down' : undefined} hint="pendente" active={f === 'seguranca'} onClick={() => toggle('seguranca')} />
        <Kpi label="Aguardando reiniciar" value={count('aguardando')} tone={count('aguardando') ? 'warn' : undefined} active={f === 'aguardando'} onClick={() => toggle('aguardando')} />
        <Kpi label="Sem comunicar há 7+ dias" value={count('offline7')} tone={count('offline7') ? 'warn' : undefined} active={f === 'offline7'} onClick={() => toggle('offline7')} />
        <Kpi label="Windows sem suporte" value={count('semSuporte')} tone={count('semSuporte') ? 'down' : undefined} hint="ex.: Windows 10" active={f === 'semSuporte'} onClick={() => toggle('semSuporte')} />
        <Kpi label="Disco quase cheio" value={count('disco')} tone={count('disco') ? 'down' : undefined} hint="90% ou mais usado" active={f === 'disco'} onClick={() => toggle('disco')} />
        <Kpi label="Proteção com problema" value={count('protecao')} tone={count('protecao') ? 'down' : undefined} hint="antivírus ou firewall" active={f === 'protecao'} onClick={() => toggle('protecao')} />
        <Kpi label="Sem coletor" value={count('semColetor')} hint="sem SO/atualizações" active={f === 'semColetor'} onClick={() => toggle('semColetor')} />
      </div>
      {shown.length === 0 ? <Empty>Nenhum computador com esse filtro.</Empty> : (
        <div className="table-wrap">
          <table className="table cards-sm reports-table">
            <thead><tr>
              <th>Computador</th><th>Último logon</th><th>Sistema</th><th>Última reinicialização</th><th>Atualizações</th><th>Disco</th><th>Proteção</th><th>Última vez ligado</th>
            </tr></thead>
            <tbody>
              {shown.map((r) => (
                <tr key={(r.deviceId ?? '') + r.name}>
                  <td>
                    <span className="strong" title={r.hardware ? hardwareLine(r.hardware) : undefined}>{r.name}</span>{!r.registered && <span className="tag tag-muted" title="Envia dados do coletor, mas não está cadastrado em Equipamentos">sem cadastro</span>}
                    <div className="muted small">{[r.siteName, r.sector, r.ip].filter(Boolean).join(' · ') || '—'}</div>
                  </td>
                  <td data-label="Último logon">
                    {r.lastLogonUser ? <>{r.lastLogonUser}<div className="muted small">{fmtDateTime(r.lastLogonAt)}</div></> : <span className="muted">—</span>}
                    {r.currentUser && r.currentUser !== r.lastLogonUser && <div className="small">agora: {r.currentUser}</div>}
                  </td>
                  <td data-label="Sistema">
                    {r.osLabel ?? <span className="muted">—</span>}
                    {r.osUnsupported && <div><span className="tag tag-critical" title="A Microsoft não envia mais atualizações de segurança">SEM SUPORTE</span></div>}
                  </td>
                  <td data-label="Reinicialização">
                    {r.lastBootAt ? <><span className={(r.daysSinceBoot ?? 0) >= 30 ? 'tone-text-warn strong' : ''}>{days(r.daysSinceBoot)}</span><div className="muted small">{fmtDateTime(r.lastBootAt)}</div></> : <span className="muted">—</span>}
                  </td>
                  <td data-label="Atualizações">
                    {r.pending == null ? <span className="muted">—</span> : r.pending === 0 ? <span className="tone-text-ok">Em dia</span> : (
                      <><span className={r.security ? 'tone-text-down strong' : 'tone-text-warn'}>{r.pending} pendente{r.pending > 1 ? 's' : ''}</span>
                        {!!r.security && <div className="small tone-text-down">{r.security} de segurança</div>}</>
                    )}
                    {r.rebootPending && <div className="small tone-text-warn">aguardando reiniciar</div>}
                  </td>
                  <td data-label="Disco">
                    {r.fullestDrive == null ? <span className="muted">—</span> : (
                      <div title={r.disks?.map(diskText).join('\n')}>
                        <DiskBar used={r.fullestUsedPercent} />
                        <div className={`small ${r.disksFull ? 'tone-text-down strong' : 'muted'}`}>
                          {r.fullestDrive} {pct0(r.fullestUsedPercent)}<br />{fmtGb(r.fullestFreeGb)} livres
                        </div>
                      </div>
                    )}
                  </td>
                  <td data-label="Proteção">
                    {r.collectedAt == null || (r.antivirusName == null && r.firewallEnabled == null && r.bitLockerOn == null) ? <span className="muted">—</span> : (
                      <>
                        {r.protectionIssues?.length
                          ? r.protectionIssues.map((p) => <div key={p} className="small tone-text-down strong">{p}</div>)
                          : <span className="tone-text-ok" title={r.antivirusName ?? undefined}>OK</span>}
                        {r.bitLockerOn === false && <div className="muted small">sem BitLocker</div>}
                      </>
                    )}
                  </td>
                  <td data-label="Última vez ligado">
                    {r.daysOffline === 0 ? <span className="tone-text-ok">Ligado agora</span>
                      : r.lastOnlineAt ? <><span className={(r.daysOffline ?? 0) >= 7 ? 'tone-text-down strong' : ''}>há {days(r.daysOffline)}</span><div className="muted small">{fmtDateTime(r.lastOnlineAt)}</div></>
                      : <span className="muted">—</span>}
                    {r.remoteInstalled && <div className="muted small">acesso remoto {r.remoteOnline ? 'online' : 'offline'}</div>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="muted small reports-note">Disco: o mais cheio de cada computador (alerta com 90% ou mais). Proteção: antivírus ligado e atualizado e firewall ligado; BitLocker aparece à parte. Último logon: o usuário mais recente visto pelo coletor (perfil usado por último) ou pelo acesso remoto. Última vez ligado: agora, se responde ao agente; senão, quando parou de responder (ou o último envio do coletor/acesso remoto, o que for mais recente).</p>
    </>
  );
}

// ------------------------------------------------------------------ rede (switches, antenas...)

const LONG_UPTIME_DAYS = 90; // igual a FirmwareRules.LongUptimeDays
const FIRMWARE_LABELS: Record<FirmwareCheck, string> = {
  NoBaseline: 'Sem versão recomendada', Unknown: 'Versão não informada', UpToDate: 'Em dia', Outdated: 'Desatualizado', Newer: 'Mais nova que a recomendada',
};

type NetFilter = 'todos' | 'reiniciar90' | 'desatualizado' | 'semLeitura' | 'semRecomendada';
const NET_FILTERS: Record<NetFilter, (r: NetworkReportRow) => boolean> = {
  todos: () => true,
  reiniciar90: (r) => (r.daysSinceBoot ?? 0) >= LONG_UPTIME_DAYS,
  desatualizado: (r) => r.firmwareCheck === 'Outdated',
  semLeitura: (r) => r.enabled && (!r.snmpEnabled || r.noSnmpData),
  semRecomendada: (r) => r.firmwareCheck === 'NoBaseline' && !!(r.model || r.firmware),
};

function FirmwareTag({ r }: { r: NetworkReportRow }) {
  const c = r.firmwareCheck;
  if (c === 'NoBaseline') return null;
  const cls = c === 'Outdated' ? 'tag tag-critical' : c === 'UpToDate' ? 'tag tag-ok' : 'tag tag-muted';
  const title = r.recommended ? `Recomendada: ${r.recommended} (regra "${r.baselineMatch}")` : undefined;
  return <span className={cls} title={title}>{c === 'Outdated' ? `atualizar p/ ${r.recommended}` : FIRMWARE_LABELS[c]}</span>;
}

function Network({ rows, onSheet, onChanged }: { rows: NetworkReportRow[]; onSheet: (s: Sheet) => void; onChanged: () => void }) {
  const [f, setF] = useState<NetFilter>('todos');
  const [baselines, setBaselines] = useState<{ prefill?: { match: string; recommended: string } } | null>(null);
  const count = (k: NetFilter) => rows.filter(NET_FILTERS[k]).length;
  const toggle = (k: NetFilter) => setF((cur) => (cur === k ? 'todos' : k));
  const shown = rows.filter(NET_FILTERS[f]);
  useSheet(onSheet, () => ({
    name: 'Rede',
    headers: ['Equipamento', 'Filial', 'Setor', 'IP', 'Tipo', 'Status', 'Modelo', 'Firmware', 'Versão recomendada', 'Situação do firmware',
      'Última reinicialização', 'Dias sem reiniciar', 'SNMP', 'Última leitura SNMP', 'Descrição (SNMP)'],
    rows: shown.map((r) => [r.name, r.siteName, r.sector, r.ip, CATEGORY_LABELS[r.category] ?? r.category, statusText(r.status),
      r.model, r.firmware, r.recommended, FIRMWARE_LABELS[r.firmwareCheck], fmtDateTime(r.bootAt), r.daysSinceBoot,
      r.snmpEnabled ? 'Ligado' : 'Desligado', fmtDateTime(r.sysInfoAt), r.description]),
  }), [shown]);

  return (
    <>
      <div className="reports-kpis">
        <Kpi label="Equipamentos de rede" value={rows.length} hint="links, switches, antenas, firewalls…" active={f === 'todos'} onClick={() => setF('todos')} />
        <Kpi label={`Sem reiniciar há ${LONG_UPTIME_DAYS}+ dias`} value={count('reiniciar90')} tone={count('reiniciar90') ? 'warn' : undefined} active={f === 'reiniciar90'} onClick={() => toggle('reiniciar90')} />
        <Kpi label="Firmware desatualizado" value={count('desatualizado')} tone={count('desatualizado') ? 'down' : undefined} hint="abaixo da versão recomendada" active={f === 'desatualizado'} onClick={() => toggle('desatualizado')} />
        <Kpi label="Sem versão recomendada" value={count('semRecomendada')} hint="cadastre para comparar" active={f === 'semRecomendada'} onClick={() => toggle('semRecomendada')} />
        <Kpi label="Sem leitura SNMP" value={count('semLeitura')} hint="SNMP desligado ou sem resposta" active={f === 'semLeitura'} onClick={() => toggle('semLeitura')} />
      </div>
      <div className="reports-subfilters">
        <button className="btn btn-secondary btn-sm" onClick={() => setBaselines({})}><Icon name="settings" size={14} /> Versões recomendadas</button>
      </div>
      {shown.length === 0 ? <Empty>Nenhum equipamento de rede com esse filtro.</Empty> : (
        <div className="table-wrap">
          <table className="table cards-sm reports-table">
            <thead><tr><th>Equipamento</th><th>Modelo</th><th>Firmware</th><th>Última reinicialização</th><th>Status</th></tr></thead>
            <tbody>
              {shown.map((r) => (
                <tr key={r.id}>
                  <td>
                    <span className="strong">{r.name}</span>
                    <div className="muted small">{[CATEGORY_LABELS[r.category] ?? r.category, r.siteName, r.sector, r.ip].filter(Boolean).join(' · ')}</div>
                  </td>
                  <td data-label="Modelo">
                    {r.model ?? (r.description ? <span className="small" title={r.description}>{r.description.length > 60 ? r.description.slice(0, 60) + '…' : r.description}</span> : <span className="muted">—</span>)}
                  </td>
                  <td data-label="Firmware">
                    {r.firmware ?? <span className="muted">—</span>} <FirmwareTag r={r} />
                    {r.firmwareCheck === 'NoBaseline' && (r.model || r.firmware) && (
                      <div><button className="btn-link small" onClick={() => setBaselines({ prefill: { match: r.model ?? '', recommended: r.firmware ?? '' } })}>definir recomendada</button></div>
                    )}
                  </td>
                  <td data-label="Reinicialização">
                    {r.bootAt ? <><span className={(r.daysSinceBoot ?? 0) >= LONG_UPTIME_DAYS ? 'tone-text-warn strong' : ''}>há {days(r.daysSinceBoot)}</span><div className="muted small">{fmtDateTime(r.bootAt)}</div></>
                      : <span className="muted">—</span>}
                  </td>
                  <td data-label="Status">
                    <StatusBadge status={r.status} />
                    {!r.snmpEnabled ? <div className="muted small">SNMP desligado no cadastro</div>
                      : r.noSnmpData ? <div className="small tone-text-warn">sem resposta SNMP</div>
                      : <div className="muted small">lido {fmtDateTime(r.sysInfoAt)}</div>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="muted small reports-note">O agente lê por SNMP, de hora em hora, o modelo, a versão do firmware e há quanto tempo o equipamento está ligado (precisa do SNMP ligado no cadastro e no equipamento, e do agente 1.1.13 ou mais novo). Em "Versões recomendadas" você diz qual versão cada modelo deve ter; quem estiver abaixo aparece como desatualizado.</p>
      {baselines && <FirmwareDrawer prefill={baselines.prefill} onClose={() => setBaselines(null)} onChanged={onChanged} />}
    </>
  );
}

function FirmwareDrawer({ prefill, onClose, onChanged }: { prefill?: { match: string; recommended: string }; onClose: () => void; onChanged: () => void }) {
  const list = useAsync(() => api.firmware.list(), []);
  const [form, setForm] = useState<{ id?: string; match: string; recommended: string; notes: string } | null>(
    prefill ? { match: prefill.match, recommended: prefill.recommended, notes: '' } : null);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  async function save() {
    if (!form) return;
    setSaving(true); setError(null);
    try {
      const input = { match: form.match, recommended: form.recommended, notes: form.notes || null };
      if (form.id) await api.firmware.update(form.id, input); else await api.firmware.create(input);
      setForm(null); list.reload(); onChanged();
    } catch (e) { setError(errorMessage(e)); } finally { setSaving(false); }
  }
  async function remove(b: FirmwareBaseline) {
    if (!window.confirm(`Excluir a versão recomendada de "${b.match}"?`)) return;
    setError(null);
    try { await api.firmware.remove(b.id); list.reload(); onChanged(); } catch (e) { setError(errorMessage(e)); }
  }

  return (
    <Drawer title="Versões recomendadas de firmware" onClose={onClose} error={error} footer={form ? <>
      <button className="btn btn-secondary" onClick={() => setForm(null)}>Cancelar</button>
      <button className="btn btn-primary" onClick={save} disabled={saving}>{saving ? 'Salvando…' : 'Salvar'}</button>
    </> : <>
      <button className="btn btn-secondary" onClick={onClose}>Fechar</button>
      <button className="btn btn-primary" onClick={() => setForm({ match: '', recommended: '', notes: '' })}><Icon name="plus" size={15} /> Nova versão</button>
    </>}>
      {form ? (
        <>
          <Field label="Modelo (ou parte do nome) *" help='Comparado com o modelo e a descrição que o equipamento informa. Ex.: "C2960X", "UAP-AC-Pro", "RouterOS".'>
            <input value={form.match} onChange={(e) => setForm({ ...form, match: e.target.value })} maxLength={120} autoFocus />
          </Field>
          <Field label="Versão recomendada *" help="Quem tiver versão menor aparece como desatualizado. Ex.: 15.2(7)E8 ou 6.49.10.">
            <input value={form.recommended} onChange={(e) => setForm({ ...form, recommended: e.target.value })} maxLength={120} />
          </Field>
          <Field label="Observação">
            <input value={form.notes} onChange={(e) => setForm({ ...form, notes: e.target.value })} maxLength={500} placeholder="Ex.: corrige falha de segurança" />
          </Field>
        </>
      ) : list.error ? <ErrorBox error={list.error} onRetry={list.reload} />
        : !list.data ? <Loading />
        : list.data.length === 0 ? <EmptyState icon="info" title="Nenhuma versão cadastrada">Cadastre a versão de firmware que cada modelo deve ter para o relatório mostrar quem está desatualizado.</EmptyState>
        : (
          <table className="table">
            <thead><tr><th>Modelo</th><th>Versão</th><th /></tr></thead>
            <tbody>
              {list.data.map((b) => (
                <tr key={b.id}>
                  <td><span className="strong">{b.match}</span>{b.notes && <div className="muted small">{b.notes}</div>}</td>
                  <td>{b.recommended}</td>
                  <td className="row-actions">
                    <button className="icon-btn" aria-label="Editar" onClick={() => setForm({ id: b.id, match: b.match, recommended: b.recommended, notes: b.notes ?? '' })}><Icon name="edit" size={15} /></button>
                    <button className="icon-btn" aria-label="Excluir" onClick={() => remove(b)}><Icon name="trash" size={15} /></button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
    </Drawer>
  );
}

// ------------------------------------------------------------------ equipamentos

function Devices({ rows, onSheet }: { rows: DeviceReportRow[]; onSheet: (s: Sheet) => void }) {
  const [onlyOutages, setOnlyOutages] = useState(false);
  const [category, setCategory] = useState('');
  const shown = rows.filter((r) => (!onlyOutages || r.outages > 0) && (!category || r.category === category));
  const measured = shown.filter((r) => r.availabilityPercent != null);
  const avg = measured.length ? measured.reduce((a, r) => a + r.availabilityPercent!, 0) / measured.length : null;
  const downNow = shown.filter((r) => r.enabled && r.status === 'Down' && !r.mayBeOff).length;
  const categories = [...new Set(rows.map((r) => r.category))].sort((a, b) => CATEGORY_LABELS[a].localeCompare(CATEGORY_LABELS[b], 'pt-BR'));
  useSheet(onSheet, () => ({
    name: 'Equipamentos',
    headers: ['Equipamento', 'Filial', 'Setor', 'IP', 'Categoria', 'Crítico', 'Link', 'Monitorado', 'Status agora', 'Desde', 'Última vez online',
      'Disponibilidade (%)', 'Quedas', 'Tempo fora (min)', 'Maior queda (min)'],
    rows: shown.map((r) => [r.name, r.siteName, r.sector, r.ip, CATEGORY_LABELS[r.category], yesNo(r.isCritical), yesNo(r.isLink), yesNo(r.enabled),
      statusText(r.status, r.mayBeOff), fmtDateTime(r.since), fmtDateTime(r.lastOnlineAt), r.availabilityPercent, r.outages, r.downMinutes, r.longestMinutes]),
  }), [shown]);

  return (
    <>
      <div className="reports-kpis">
        <Kpi label="Equipamentos" value={shown.length} />
        <Kpi label="Disponibilidade média" value={fmtPct(avg, 2)} tone={avg == null ? undefined : avg >= 99.5 ? 'ok' : avg >= 98 ? 'warn' : 'down'} />
        <Kpi label="Quedas no período" value={shown.reduce((a, r) => a + r.outages, 0)} />
        <Kpi label="Tempo fora (soma)" value={<span className="small-value">{fmtMinutes(shown.reduce((a, r) => a + r.downMinutes, 0))}</span>} />
        <Kpi label="Fora agora" value={downNow} tone={downNow ? 'down' : 'ok'} />
      </div>
      <div className="reports-subfilters">
        <select value={category} onChange={(e) => setCategory(e.target.value)} aria-label="Categoria">
          <option value="">Todas as categorias</option>
          {categories.map((c) => <option key={c} value={c}>{CATEGORY_LABELS[c]}</option>)}
        </select>
        <label className="check-inline"><input type="checkbox" checked={onlyOutages} onChange={(e) => setOnlyOutages(e.target.checked)} /> Só com quedas</label>
      </div>
      {shown.length === 0 ? <Empty>Nenhum equipamento com esse filtro.</Empty> : (
        <div className="table-wrap">
          <table className="table cards-sm reports-table">
            <thead><tr><th>Equipamento</th><th>Categoria</th><th>Status agora</th><th>Última vez online</th><th className="num">Disponibilidade</th><th className="num">Quedas</th><th className="num">Tempo fora</th><th className="num">Maior queda</th></tr></thead>
            <tbody>
              {shown.map((r) => (
                <tr key={r.id} className={r.enabled ? '' : 'row-disabled'}>
                  <td><span className="strong">{r.name}</span>{r.isCritical && <span className="tag tag-critical">CRÍTICO</span>}{r.isLink && <span className="tag tag-info">LINK</span>}
                    <div className="muted small">{[r.siteName, r.sector, r.ip].filter(Boolean).join(' · ')}</div></td>
                  <td data-label="Categoria">{CATEGORY_LABELS[r.category]}</td>
                  <td data-label="Status">{r.enabled ? <StatusBadge status={r.status} off={r.mayBeOff} /> : <span className="badge tone-unknown">Pausado</span>}
                    {r.since && <div className="muted small">desde {fmtDateTime(r.since)}</div>}</td>
                  <td data-label="Última vez online">{r.status === 'Up' || r.status === 'Degraded' ? <span className="tone-text-ok">Agora</span> : fmtDateTime(r.lastOnlineAt)}</td>
                  <td data-label="Disponibilidade" className={`num ${availTone(r.availabilityPercent)}`} title={r.availabilityPercent == null ? (r.mayBeOff ? 'Pode ficar desligado: não entra na disponibilidade' : 'Não medido') : undefined}>{fmtPct(r.availabilityPercent, 2)}</td>
                  <td data-label="Quedas" className="num">{r.outages}</td>
                  <td data-label="Tempo fora" className="num">{r.downMinutes ? fmtMinutes(r.downMinutes) : '—'}</td>
                  <td data-label="Maior queda" className="num">{r.longestMinutes ? fmtMinutes(r.longestMinutes) : '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="muted small reports-note">Notebooks e outros marcados "pode ficar desligado" mostram as quedas, mas não entram na disponibilidade. Tempo sem monitoramento (agente parado) não conta.</p>
    </>
  );
}

// ------------------------------------------------------------------ links

function Links({ rows, onSheet }: { rows: LinkReportRow[]; onSheet: (s: Sheet) => void }) {
  const byProvider = useMemo(() => {
    const m = new Map<string, LinkReportRow[]>();
    rows.forEach((r) => { const k = r.provider ?? 'Sem operadora'; m.set(k, [...(m.get(k) ?? []), r]); });
    return [...m.entries()].map(([name, list]) => {
      const meas = list.filter((r) => r.availabilityPercent != null);
      return {
        name, links: list.length, outages: list.reduce((a, r) => a + r.outages, 0), down: list.reduce((a, r) => a + r.downMinutes, 0),
        avail: meas.length ? meas.reduce((a, r) => a + r.availabilityPercent!, 0) / meas.length : null,
      };
    }).sort((a, b) => (a.avail ?? 101) - (b.avail ?? 101));
  }, [rows]);
  const meas = rows.filter((r) => r.availabilityPercent != null);
  const avg = meas.length ? meas.reduce((a, r) => a + r.availabilityPercent!, 0) / meas.length : null;
  useSheet(onSheet, () => ({
    name: 'Links',
    headers: ['Filial', 'Link', 'Operadora', 'Papel', 'Circuito', 'Velocidade (Mb)', 'IP', 'Status agora', 'Desde', 'Disponibilidade (%)', 'Quedas',
      'Tempo fora (min)', 'Maior queda (min)', 'Tempo médio de reparo (min)'],
    rows: rows.map((r) => [r.siteName, r.name, r.provider, LINK_ROLE_LABELS[r.role], r.circuitId, r.bandwidthMbps, r.ip, r.enabled ? statusText(r.status) : 'Pausado',
      fmtDateTime(r.since), r.availabilityPercent, r.outages, r.downMinutes, r.longestMinutes, r.avgRepairMinutes]),
  }), [rows]);

  if (rows.length === 0) return <Empty>Nenhum link cadastrado. Marque "Link da filial" no cadastro do equipamento.</Empty>;
  return (
    <>
      <div className="reports-kpis">
        <Kpi label="Links" value={rows.length} hint={`${byProvider.length} operadora${byProvider.length > 1 ? 's' : ''}`} />
        <Kpi label="Disponibilidade média" value={fmtPct(avg, 2)} tone={avg == null ? undefined : avg >= 99.5 ? 'ok' : avg >= 98 ? 'warn' : 'down'} />
        <Kpi label="Quedas no período" value={rows.reduce((a, r) => a + r.outages, 0)} />
        <Kpi label="Tempo fora (soma)" value={<span className="small-value">{fmtMinutes(rows.reduce((a, r) => a + r.downMinutes, 0))}</span>} />
      </div>
      <h3 className="section-title">Por operadora</h3>
      <div className="table-wrap">
        <table className="table cards-sm reports-table">
          <thead><tr><th>Operadora</th><th className="num">Links</th><th className="num">Disponibilidade média</th><th className="num">Quedas</th><th className="num">Tempo fora</th></tr></thead>
          <tbody>{byProvider.map((p) => (
            <tr key={p.name}><td className="strong">{p.name}</td><td data-label="Links" className="num">{p.links}</td>
              <td data-label="Disponibilidade" className={`num ${availTone(p.avail)}`}>{fmtPct(p.avail, 2)}</td>
              <td data-label="Quedas" className="num">{p.outages}</td><td data-label="Tempo fora" className="num">{p.down ? fmtMinutes(p.down) : '—'}</td></tr>
          ))}</tbody>
        </table>
      </div>
      <h3 className="section-title">Por link</h3>
      <div className="table-wrap">
        <table className="table cards-sm reports-table">
          <thead><tr><th>Link</th><th>Operadora</th><th>Status agora</th><th className="num">Disponibilidade</th><th className="num">Quedas</th><th className="num">Tempo fora</th><th className="num">Maior queda</th><th className="num">Reparo médio</th></tr></thead>
          <tbody>{rows.map((r) => (
            <tr key={r.id} className={r.enabled ? '' : 'row-disabled'}>
              <td><span className="strong">{r.siteName}</span> <span className="tag tag-info">{LINK_ROLE_LABELS[r.role].toUpperCase()}</span>
                <div className="muted small">{[r.name, r.circuitId && `circuito ${r.circuitId}`, r.bandwidthMbps && `${r.bandwidthMbps} Mb`, r.ip].filter(Boolean).join(' · ')}</div></td>
              <td data-label="Operadora">{r.provider ?? <span className="muted">—</span>}</td>
              <td data-label="Status">{r.enabled ? <StatusBadge status={r.status} /> : <span className="badge tone-unknown">Pausado</span>}</td>
              <td data-label="Disponibilidade" className={`num ${availTone(r.availabilityPercent)}`}>{fmtPct(r.availabilityPercent, 2)}</td>
              <td data-label="Quedas" className="num">{r.outages}</td>
              <td data-label="Tempo fora" className="num">{r.downMinutes ? fmtMinutes(r.downMinutes) : '—'}</td>
              <td data-label="Maior queda" className="num">{r.longestMinutes ? fmtMinutes(r.longestMinutes) : '—'}</td>
              <td data-label="Reparo médio" className="num">{fmtMinutes(r.avgRepairMinutes)}</td>
            </tr>
          ))}</tbody>
        </table>
      </div>
    </>
  );
}

// ------------------------------------------------------------------ ocorrências

function Outages({ report, filter, onSheet }: { report: { rows: OutageReportRow[]; truncated: boolean }; filter: (r: OutageReportRow) => boolean; onSheet: (s: Sheet) => void }) {
  const [onlyLinks, setOnlyLinks] = useState(false);
  const [hideOff, setHideOff] = useState(true);
  const shown = report.rows.filter((r) => filter(r) && (!onlyLinks || r.isLink) && (!hideOff || !r.mayBeOff));
  const open = shown.filter((r) => !r.endedAt).length;
  useSheet(onSheet, () => ({
    name: 'Ocorrências',
    headers: ['Equipamento', 'Filial', 'Categoria', 'Link', 'Tipo', 'Motivo', 'Início', 'Fim', 'Duração (min)'],
    rows: shown.map((r) => [r.deviceName, r.siteName, CATEGORY_LABELS[r.category], yesNo(r.isLink), r.status === 'Down' ? 'Fora' : 'Com problema',
      r.reason, fmtDateTime(r.startedAt), r.endedAt ? fmtDateTime(r.endedAt) : 'em andamento', r.durationMinutes]),
  }), [shown]);

  return (
    <>
      <div className="reports-kpis">
        <Kpi label="Ocorrências" value={shown.length} />
        <Kpi label="Ainda em andamento" value={open} tone={open ? 'down' : 'ok'} />
        <Kpi label="Tempo total" value={<span className="small-value">{fmtMinutes(shown.reduce((a, r) => a + r.durationMinutes, 0))}</span>} />
        <Kpi label="De links" value={shown.filter((r) => r.isLink).length} />
      </div>
      <div className="reports-subfilters">
        <label className="check-inline"><input type="checkbox" checked={onlyLinks} onChange={(e) => setOnlyLinks(e.target.checked)} /> Só links</label>
        <label className="check-inline"><input type="checkbox" checked={hideOff} onChange={(e) => setHideOff(e.target.checked)} /> Esconder notebooks desligados</label>
      </div>
      {report.truncated && <div className="alert alert-warn"><Icon name="alert" size={16} /> <span>Muitas ocorrências: mostrando as 5.000 mais recentes. Diminua o período.</span></div>}
      {shown.length === 0 ? <Empty>Nenhuma queda no período. 🎉</Empty> : (
        <div className="table-wrap">
          <table className="table cards-sm reports-table">
            <thead><tr><th>Equipamento</th><th>Tipo</th><th>Motivo</th><th>Início</th><th>Fim</th><th className="num">Duração</th></tr></thead>
            <tbody>{shown.map((r) => (
              <tr key={r.id}>
                <td><span className="strong">{r.deviceName}</span>{r.isLink && <span className="tag tag-info">LINK</span>}
                  <div className="muted small">{r.siteName} · {CATEGORY_LABELS[r.category]}</div></td>
                <td data-label="Tipo">{r.status === 'Down' ? <span className={r.mayBeOff ? 'muted' : 'tone-text-down'}>{r.mayBeOff ? 'Desligado' : 'Fora'}</span> : <span className="tone-text-warn">Com problema</span>}</td>
                <td data-label="Motivo">{r.reason ?? <span className="muted">—</span>}</td>
                <td data-label="Início">{fmtDateTime(r.startedAt)}</td>
                <td data-label="Fim">{r.endedAt ? fmtDateTime(r.endedAt) : <span className="tone-text-down strong">em andamento</span>}</td>
                <td data-label="Duração" className="num">{fmtMinutes(r.durationMinutes)}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      )}
    </>
  );
}

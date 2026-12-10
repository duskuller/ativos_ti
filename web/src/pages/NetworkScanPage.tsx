// Equipamentos → "Procurar na rede": o agente varre uma faixa de IPs da filial e sugere o que encontrou.
import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, errorMessage, type BulkResult, type DeviceCategory, type ScanHost, type ScanView } from '../api';
import { Icon } from '../components/Icon';
import { TypePicker } from '../components/TypePicker';
import { ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { pollScan, portLabel, scanFinished, suggestRange } from '../lib/scan';
import { useAsync } from '../lib/useAsync';

/** Escolha de cada host: tipo padrão ("Printer") ou grupo da empresa ("g:<id>"). */
interface Pick { checked: boolean; name: string; kind: string }

const ipKey = (ip: string) => ip.split('.').map((n) => n.padStart(3, '0')).join('.');

export function NetworkScanPage() {
  const [params] = useSearchParams();
  const sites = useAsync(() => api.sites.list());
  const devices = useAsync(() => api.devices.list());
  const groups = useAsync(() => api.groups.get().catch(() => null));
  const custom = groups.data?.custom ?? [];

  const [siteId, setSiteId] = useState(params.get('filial') ?? '');
  const [target, setTarget] = useState('');
  const [touched, setTouched] = useState(false);
  const [scan, setScan] = useState<ScanView | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [starting, setStarting] = useState(false);
  const [picks, setPicks] = useState<Record<string, Pick>>({});
  const [adding, setAdding] = useState(false);
  const [result, setResult] = useState<BulkResult | null>(null);
  const [addError, setAddError] = useState<string | null>(null);
  const [bulkKind, setBulkKind] = useState('');
  const stop = useRef<() => void>();
  useEffect(() => () => stop.current?.(), []);

  // Filial padrão + faixa sugerida pelo link principal (até a pessoa digitar outra).
  useEffect(() => {
    if (!siteId && sites.data?.length) setSiteId(sites.data[0].id);
  }, [sites.data, siteId]);
  useEffect(() => {
    if (touched || !sites.data || !devices.data) return;
    setTarget(suggestRange(sites.data.find((s) => s.id === siteId), devices.data));
  }, [siteId, sites.data, devices.data, touched]);

  // Hosts novos entram marcados com o nome e o tipo sugeridos; os já cadastrados, desmarcados.
  useEffect(() => {
    if (!scan) return;
    setPicks((p) => {
      const next = { ...p };
      for (const h of scan.hosts) {
        if (!next[h.ip]) next[h.ip] = { checked: !h.existingName, name: h.suggestedName || h.ip, kind: h.suggestedCategory };
      }
      return next;
    });
  }, [scan]);

  async function start(e: React.FormEvent) {
    e.preventDefault();
    if (!siteId) return setError('Escolha a filial.');
    if (!target.trim()) return setError('Informe a faixa de IPs (ex.: 10.2.1.0/24).');
    stop.current?.();
    setError(null); setScan(null); setPicks({}); setResult(null); setAddError(null);
    setStarting(true);
    try {
      const s = await api.scans.start(siteId, target.trim());
      setScan(s);
      if (!scanFinished(s)) stop.current = pollScan(s.id, setScan, setError);
    } catch (ex) {
      setError(errorMessage(ex));
    } finally {
      setStarting(false);
    }
  }

  const hosts = useMemo(() => [...(scan?.hosts ?? [])].sort((a, b) => ipKey(a.ip).localeCompare(ipKey(b.ip))), [scan]);
  const selected = hosts.filter((h) => picks[h.ip]?.checked);
  const newHosts = hosts.filter((h) => !h.existingName);
  const running = scan != null && !scanFinished(scan);
  const intercepted = scan?.interceptedPorts ?? [];
  const pct = scan && scan.total > 0 ? Math.round((scan.scanned / scan.total) * 100) : 0;
  const siteName = sites.data?.find((s) => s.id === siteId)?.name;

  const setPick = (ip: string, patch: Partial<Pick>) => setPicks((p) => ({ ...p, [ip]: { ...p[ip], ...patch } }));
  /** "Tipo para os selecionados": aplica o mesmo tipo/grupo a todos os marcados. */
  const applyKindToSelected = () => {
    if (!bulkKind) return;
    setPicks((p) => Object.fromEntries(Object.entries(p).map(([ip, v]) => [ip, v.checked ? { ...v, kind: bulkKind } : v])));
  };

  async function add() {
    if (!scan || selected.length === 0) return;
    setAdding(true); setAddError(null); setResult(null);
    try {
      const r = await api.devices.bulk(scan.siteId, selected.map((h) => {
        const pk = picks[h.ip];
        const isGroup = pk.kind.startsWith('g:');
        return {
          ip: h.ip, name: pk.name.trim() || h.ip,
          category: (isGroup ? h.suggestedCategory : pk.kind) as DeviceCategory,
          groupId: isGroup ? pk.kind.slice(2) : null,
        };
      }));
      setResult(r);
      // Marca como cadastrados (para não adicionar de novo).
      setScan((s) => s && { ...s, hosts: s.hosts.map((h) => (picks[h.ip]?.checked ? { ...h, existingName: h.existingName ?? (picks[h.ip].name || h.ip) } : h)) });
      setPicks((p) => Object.fromEntries(Object.entries(p).map(([k, v]) => [k, { ...v, checked: false }])));
      void devices.reload();
    } catch (ex) {
      setAddError(errorMessage(ex));
    } finally {
      setAdding(false);
    }
  }

  return (
    <div className="page">
      <Link to="/cadastro/equipamentos" className="back-link"><Icon name="arrowLeft" size={14} /> Equipamentos</Link>
      <PageHeader title="Procurar na rede" subtitle="O agente da filial testa cada IP da faixa (ping, portas comuns e SNMP) e sugere o tipo de cada equipamento encontrado. Nada é alterado nos equipamentos." />
      {sites.error && <ErrorBox error={sites.error} onRetry={sites.reload} />}
      {sites.loading && !sites.data && <Loading />}
      {sites.data && (
        <form className="panel scan-form" onSubmit={start} noValidate>
          <div className="scan-form-row">
            <Field label="Filial">
              <select value={siteId} onChange={(e) => { setSiteId(e.target.value); setTouched(false); }} disabled={running}>
                {sites.data.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
              </select>
            </Field>
            <Field label="Faixa de IPs" help="Até /22 (1.024 endereços). Também aceita 10.2.1.10-10.2.1.50 ou um único IP.">
              <input className="mono" value={target} onChange={(e) => { setTarget(e.target.value); setTouched(true); setError(null); }} placeholder="10.2.1.0/24" spellCheck={false} disabled={running} />
            </Field>
            <div className="scan-form-action">
              <button className="btn btn-primary" disabled={starting || running}>
                <Icon name={running || starting ? 'refresh' : 'radar'} size={16} className={running || starting ? 'spin' : undefined} />
                {running ? 'Procurando…' : starting ? 'Iniciando…' : 'Iniciar varredura'}
              </button>
            </div>
          </div>
          {error && <div className="alert alert-down" role="alert"><Icon name="alert" size={16} /><span>{error}</span></div>}
        </form>
      )}

      {scan && (
        <section className="panel" aria-live="polite">
          <div className="scan-status">
            <div>
              <b>{scan.status === 'Done' ? 'Varredura concluída' : scan.status === 'Failed' ? 'A varredura falhou' : scan.status === 'Pending' ? 'Aguardando o agente…' : 'Procurando…'}</b>
              <span className="muted"> · <span className="mono">{scan.target}</span>{siteName ? ` · ${siteName}` : ''}</span>
            </div>
            <span className="muted small">{scan.scanned} de {scan.total} endereços · {hosts.length} {hosts.length === 1 ? 'equipamento encontrado' : 'equipamentos encontrados'}</span>
          </div>
          <div className="pbar scan-bar" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={pct} aria-label="Andamento da varredura">
            <div className={`pbar-fill ${scan.status === 'Failed' ? 'tone-bg-down' : scan.status === 'Done' ? 'tone-bg-ok' : 'scan-fill'}`} style={{ width: `${scan.status === 'Done' ? 100 : pct}%` }} />
          </div>
          {scan.status === 'Failed' && <div className="alert alert-down" role="alert"><Icon name="alert" size={16} /><span>{scan.error ?? 'O agente não conseguiu concluir a varredura.'}</span></div>}
          {scan.status === 'Done' && hosts.length === 0 && (
            <div className="empty" style={{ marginTop: 14 }}><Icon name="radar" size={28} /><h3>Nenhum equipamento respondeu nessa faixa</h3><div className="empty-body">Confira a faixa de IPs ou se o agente está na mesma rede da filial.</div></div>
          )}

          {hosts.length > 0 && (
            <>
              {intercepted.length > 0 && (
                <div className="alert alert-warn" role="note">
                  <Icon name="info" size={16} />
                  <span>
                    A porta {intercepted.join(', ')} (telefone) respondeu em quase todos os IPs. Normalmente é o firewall/roteador
                    da rede respondendo no lugar dos equipamentos (função "SIP ALG"), por isso ela foi ignorada para sugerir o tipo.
                    Confira o tipo de cada equipamento antes de adicionar.
                    {(scan.hiddenPhantoms ?? 0) > 0 && <> {scan.hiddenPhantoms} {scan.hiddenPhantoms === 1 ? 'IP vazio que só o firewall respondeu foi escondido' : 'IPs vazios que só o firewall respondeu foram escondidos'}.</>}
                  </span>
                </div>
              )}
              <div className="scan-toolbar">
                <button type="button" className="btn btn-secondary btn-sm" onClick={() => setPicks((p) => Object.fromEntries(Object.entries(p).map(([ip, v]) => [ip, { ...v, checked: newHosts.some((h) => h.ip === ip) }])))} disabled={newHosts.length === 0}>
                  Selecionar todos os novos ({newHosts.length})
                </button>
                <button type="button" className="btn-link small" onClick={() => setPicks((p) => Object.fromEntries(Object.entries(p).map(([ip, v]) => [ip, { ...v, checked: false }])))}>Limpar seleção</button>
                <span className="scan-bulk-type">
                  <TypePicker value={bulkKind} onChange={setBulkKind} groups={custom} placeholder="Tipo para os selecionados…" label="Tipo para os selecionados" />
                  <button type="button" className="btn btn-secondary btn-sm" onClick={applyKindToSelected} disabled={!bulkKind || selected.length === 0}>
                    Aplicar aos {selected.length} selecionados
                  </button>
                </span>
              </div>
              <div className="table-wrap">
                <table className="table scan-table cards-sm">
                  <thead><tr><th><span className="sr-only">Adicionar</span></th><th>IP</th><th>Nome</th><th>Tipo</th><th>Portas abertas</th></tr></thead>
                  <tbody>
                    {hosts.map((h) => <HostRow key={h.ip} h={h} pick={picks[h.ip]} onChange={(p) => setPick(h.ip, p)} custom={custom} hidePorts={intercepted} />)}
                  </tbody>
                </table>
              </div>
              <div className="sticky-actions">
                <span className="muted">{selected.length} {selected.length === 1 ? 'selecionado' : 'selecionados'}</span>
                <button className="btn btn-primary" onClick={add} disabled={adding || selected.length === 0}>
                  <Icon name="plus" size={16} /> {adding ? 'Adicionando…' : `Adicionar ${selected.length} ${selected.length === 1 ? 'equipamento' : 'equipamentos'}`}
                </button>
              </div>
            </>
          )}
          {addError && <div className="alert alert-down" role="alert"><Icon name="alert" size={16} /><span>{addError}</span></div>}
          {result && (
            <div className="alert alert-ok" role="status">
              <Icon name="checkCircle" size={16} />
              <span>
                {result.created} {result.created === 1 ? 'adicionado' : 'adicionados'}{result.skipped > 0 ? `, ${result.skipped} já ${result.skipped === 1 ? 'existia' : 'existiam'}` : ''}.{' '}
                <Link to={`/cadastro/equipamentos?unidade=${scan.siteId}`}>Ver os equipamentos de {siteName ?? 'filial'}</Link>
              </span>
            </div>
          )}
        </section>
      )}
    </div>
  );
}

function HostRow({ h, pick, onChange, custom, hidePorts }: {
  h: ScanHost; pick?: Pick; onChange: (p: Partial<Pick>) => void; custom: { id: string; name: string }[]; hidePorts: number[];
}) {
  if (!pick) return null;
  const ports = h.openPorts.filter((p) => !hidePorts.includes(p));
  const existing = h.existingName != null;
  const secondary = [h.hostname, h.snmpSysName && h.snmpSysName !== h.hostname ? h.snmpSysName : null, h.snmpSysDescr].filter(Boolean).join(' · ');
  return (
    <tr className={existing ? 'scan-existing' : ''}>
      <td className="cell-check">
        <input type="checkbox" checked={pick.checked} onChange={(e) => onChange({ checked: e.target.checked })} aria-label={`Adicionar ${h.ip}`} />
      </td>
      <td data-label="IP">
        <span className="mono strong">{h.ip}</span>
        {h.latencyMs != null && <div className="muted small">{Math.round(h.latencyMs)} ms</div>}
      </td>
      <td data-label="Nome">
        <input value={pick.name} onChange={(e) => onChange({ name: e.target.value })} aria-label={`Nome de ${h.ip}`} />
        {existing && <div className="small scan-existing-note">já cadastrado: {h.existingName}</div>}
        {secondary && <div className="muted small scan-secondary" title={secondary}>{secondary}</div>}
      </td>
      <td data-label="Tipo">
        <TypePicker value={pick.kind} onChange={(kind) => onChange({ kind })} groups={custom} label={`Tipo de ${h.ip}`} />
      </td>
      <td data-label="Portas">
        <div className="port-chips">
          {ports.length === 0 ? <span className="muted small">{h.openPorts.length === 0 ? 'só ping' : 'sem outras portas'}</span> : ports.map((p) => <span key={p} className="chip-sm">{portLabel(p)}</span>)}
        </div>
      </td>
    </tr>
  );
}

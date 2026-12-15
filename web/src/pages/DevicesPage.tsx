// Cadastro de equipamentos com filtros e formulário amigável.
import { useEffect, useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, errorMessage, type DeviceDto, type DeviceStatus } from '../api';
import { DeviceForm } from '../components/DeviceForm';
import { ExportMenu } from '../components/ExportMenu';
import { Icon } from '../components/Icon';
import { StatusBadge } from '../components/StatusBadge';
import { EmptyState, ErrorBox, Loading, PageHeader, Switch } from '../components/ui';
import { QuickAddDevice } from '../components/QuickAddDevice';
import { TypePicker } from '../components/TypePicker';
import { exportSheets, yesNo, type Sheet } from '../lib/exportFile';
import { fmtDateTime } from '../lib/format';
import { updatesCell } from '../lib/inventory';
import { openRemoteSession, remoteCell } from '../lib/remote';
import { CATEGORY_LABELS, CATEGORY_ORDER, DEVICE_STATUS_LABELS, LINK_ROLE_LABELS, METHOD_LABELS, linkTag, providerLookup } from '../lib/labels';
import { useAsync } from '../lib/useAsync';
import { useNow } from '../lib/useNow';

export function DevicesPage() {
  const [params, setParams] = useSearchParams();
  const devices = useAsync(() => api.devices.list());
  const sites = useAsync(() => api.sites.list());
  const groupsRes = useAsync(() => api.groups.get().catch(() => null));
  const groups = groupsRes.data?.custom ?? [];
  const groupName = (id: string | null) => (id ? groups.find((g) => g.id === id)?.name ?? null : null);
  // Só para o tooltip da etiqueta do link: sem a lista, o tooltip fica vazio (não afirma "sem operadora").
  const providers = useAsync(() => api.providers.list().catch(() => null));
  const providerName = providerLookup(providers.data);
  const [editing, setEditing] = useState<DeviceDto | 'new' | null>(null);
  const now = useNow(60_000);
  // Acesso remoto: a coluna só aparece quando o servidor tem o MeshCentral configurado.
  const remoteStatus = useAsync(() => api.remote.get().catch(() => null));
  const remoteOn = remoteStatus.data?.enabled === true;
  const [connecting, setConnecting] = useState<string | null>(null);

  const siteId = params.get('unidade') ?? '';
  const category = params.get('categoria') ?? '';
  const status = params.get('status') ?? '';
  const text = params.get('q') ?? '';

  // "?novo=1" (vindo do cadastro de filial / primeiros passos) já abre o formulário.
  // "&nome=…&ip=…" (máquina do coletor sem cadastro) já preenche nome e IP.
  const [prefill, setPrefill] = useState<{ name?: string; ip?: string } | undefined>(undefined);
  useEffect(() => {
    if (params.get('novo') === '1' && sites.data && sites.data.length > 0) {
      const nome = params.get('nome'), ip = params.get('ip');
      setPrefill(nome || ip ? { name: nome ?? undefined, ip: ip ?? undefined } : undefined);
      setEditing('new');
      const p = new URLSearchParams(params);
      p.delete('novo'); p.delete('nome'); p.delete('ip');
      setParams(p, { replace: true });
    }
  }, [params, sites.data, setParams]);

  function setFilter(key: string, value: string) {
    const p = new URLSearchParams(params);
    if (value) p.set(key, value); else p.delete(key);
    setParams(p, { replace: true });
  }

  const filtered = useMemo(() => {
    const t = text.trim().toLowerCase();
    return (devices.data ?? [])
      .filter((d) => !siteId || d.siteId === siteId)
      .filter((d) => !category || (category.startsWith('g:') ? d.groupId === category.slice(2) : d.category === category))
      .filter((d) => !status || (status === 'problem' ? d.status === 'Down' || d.status === 'Degraded' : d.status === status))
      .filter((d) => !t || [d.name, d.ip, d.sector ?? '', d.siteName].some((v) => v.toLowerCase().includes(t)))
      .sort((a, b) => a.siteName.localeCompare(b.siteName) || a.name.localeCompare(b.name));
  }, [devices.data, siteId, category, status, text]);

  /** Planilha dos equipamentos visíveis (respeita os filtros). A comunidade SNMP não vai para o arquivo. */
  function sheet(): Sheet {
    return {
      name: 'Equipamentos',
      headers: ['Filial', 'Equipamento', 'Setor', 'Tipo', 'Endereço IP / nome', 'Verificação', 'Porta TCP', 'Crítico', 'Ativo',
        'Monitorado', 'Situação', 'Motivo', 'Desde', 'Latência (ms)', 'Perda (%)', 'SNMP', 'Pode ficar desligado',
        'Link da filial', 'Operadora', 'Papel do link', 'Circuito', 'Velocidade (Mb)',
        'SO', 'Build do SO', 'Atualizações pendentes', 'De segurança', 'Programas desatualizados', 'Reinício pendente', 'Última coleta',
        ...(remoteOn ? ['Acesso remoto'] : [])],
      rows: filtered.map((d) => [d.siteName, d.name, d.sector, groupName(d.groupId) ?? CATEGORY_LABELS[d.category], d.ip,
        METHOD_LABELS[d.method] ?? d.method, d.tcpPort, yesNo(d.isCritical), yesNo(d.enabled), yesNo(d.monitored),
        DEVICE_STATUS_LABELS[d.status] ?? d.status, d.reason, d.since ? fmtDateTime(d.since) : null, d.latencyMs, d.lossPercent,
        yesNo(d.snmpEnabled), yesNo(d.mayBeOff), yesNo(d.isGateway),
        d.isGateway ? providerName(d.linkProviderId) ?? null : null,
        d.isGateway ? LINK_ROLE_LABELS[d.linkRole ?? 'Primary'] : null,
        d.isGateway ? d.circuitId ?? null : null, d.isGateway ? d.bandwidthMbps ?? null : null,
        d.inventory?.os ?? null, d.inventory?.osBuild ?? null, d.inventory?.pending ?? null, d.inventory?.security ?? null,
        d.inventory ? (d.inventory.appsAvailable ? d.inventory.apps : null) : null,
        d.inventory ? yesNo(d.inventory.rebootPending) : null, d.inventory ? fmtDateTime(d.inventory.collectedAt) : null,
        ...(remoteOn ? [remoteCell(d.category, d.remote, now, remoteStatus.data?.problem).text] : [])]),
    };
  }

  // Seleção para "Mudar tipo" (vale só para as linhas visíveis com os filtros atuais).
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [bulkKind, setBulkKind] = useState('');
  const [bulkBusy, setBulkBusy] = useState(false);
  const [bulkMsg, setBulkMsg] = useState<{ tone: 'ok' | 'down'; text: string } | null>(null);
  const selectedVisible = filtered.filter((d) => selected.has(d.id));
  const allVisibleSelected = filtered.length > 0 && selectedVisible.length === filtered.length;
  const toggleOne = (id: string, on: boolean) => setSelected((s) => { const n = new Set(s); if (on) n.add(id); else n.delete(id); return n; });
  const toggleAll = (on: boolean) => setSelected(on ? new Set(filtered.map((d) => d.id)) : new Set());

  async function applyType() {
    if (!bulkKind || selectedVisible.length === 0) return;
    const isGroup = bulkKind.startsWith('g:');
    const label = isGroup ? groupName(bulkKind.slice(2)) : CATEGORY_LABELS[bulkKind as keyof typeof CATEGORY_LABELS];
    if (!confirm(`Mudar ${selectedVisible.length} ${selectedVisible.length === 1 ? 'equipamento' : 'equipamentos'} para "${label}"?`)) return;
    setBulkBusy(true); setBulkMsg(null);
    try {
      const r = await api.devices.changeType(selectedVisible.map((d) => d.id),
        isGroup ? { groupId: bulkKind.slice(2) } : { category: bulkKind as DeviceDto['category'] });
      setBulkMsg({ tone: 'ok', text: `${r.updated} ${r.updated === 1 ? 'equipamento alterado' : 'equipamentos alterados'} para "${label}".` });
      setSelected(new Set()); setBulkKind('');
      await devices.reload();
    } catch (e) {
      setBulkMsg({ tone: 'down', text: errorMessage(e) });
    } finally {
      setBulkBusy(false);
    }
  }

  const [rowError, setRowError] = useState<{ id: string; msg: string } | null>(null);
  /** Liga/desliga o monitoramento do equipamento (otimista; volta atrás se der erro). */
  async function toggleEnabled(d: DeviceDto, enabled: boolean) {
    setRowError(null);
    devices.setData((list) => list && list.map((x) => (x.id === d.id ? { ...x, enabled } : x)));
    try {
      await api.devices.setEnabled(d.id, enabled);
    } catch (e) {
      devices.setData((list) => list && list.map((x) => (x.id === d.id ? { ...x, enabled: d.enabled } : x)));
      setRowError({ id: d.id, msg: errorMessage(e) });
    }
  }

  async function connect(d: DeviceDto) {
    setRowError(null);
    setConnecting(d.id);
    try {
      await openRemoteSession(() => api.remote.session(d.id));
    } catch (e) {
      setRowError({ id: d.id, msg: errorMessage(e) });
    } finally {
      setConnecting(null);
    }
  }

  async function remove(d: DeviceDto) {
    if (!confirm(`Excluir o equipamento "${d.name}" (${d.ip})?`)) return;
    try {
      await api.devices.remove(d.id);
      await devices.reload();
    } catch (e) {
      alert(errorMessage(e));
    }
  }

  const noSites = sites.data && sites.data.length === 0;

  return (
    <div className="page">
      <PageHeader
        title="Equipamentos"
        subtitle="Tudo o que o agente verifica a cada 5 segundos."
        actions={<>
          <ExportMenu disabled={!filtered.length} options={[
            { label: 'Excel (.xlsx)', hint: `${filtered.length} equipamento(s) da lista (com os filtros)`, run: () => exportSheets('equipamentos', [sheet()], 'xlsx') },
            { label: 'CSV', hint: 'Texto separado por ";" (abre no Excel)', run: () => exportSheets('equipamentos', [sheet()], 'csv') },
          ]} />
          <Link className="btn btn-secondary" to="/cadastro/importar-planilha"><Icon name="upload" size={16} /> Importar planilha</Link>
          <Link className={`btn btn-secondary${noSites ? ' disabled' : ''}`} to={`/cadastro/equipamentos/procurar${siteId ? `?filial=${siteId}` : ''}`}><Icon name="radar" size={16} /> Procurar na rede</Link>
          <button className="btn btn-primary" onClick={() => setEditing('new')} disabled={!!noSites}><Icon name="plus" size={16} /> Novo equipamento</button>
        </>}
      />
      {sites.data && sites.data.length > 0 && (
        <QuickAddDevice sites={sites.data} defaultSiteId={siteId || undefined} onAdded={() => void devices.reload()} />
      )}

      <div className="filters">
        <select value={siteId} onChange={(e) => setFilter('unidade', e.target.value)} aria-label="Filial">
          <option value="">Todas as filiais</option>
          {(sites.data ?? []).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
        </select>
        <select value={category} onChange={(e) => setFilter('categoria', e.target.value)} aria-label="Categoria">
          <option value="">Todas as categorias</option>
          {groups.length > 0 ? (
            <>
              <optgroup label="Tipos">
                {CATEGORY_ORDER.map((c) => <option key={c} value={c}>{CATEGORY_LABELS[c]}</option>)}
              </optgroup>
              <optgroup label="Grupos da empresa">
                {groups.map((g) => <option key={g.id} value={`g:${g.id}`}>{g.name}</option>)}
              </optgroup>
            </>
          ) : CATEGORY_ORDER.map((c) => <option key={c} value={c}>{CATEGORY_LABELS[c]}</option>)}
        </select>
        <select value={status} onChange={(e) => setFilter('status', e.target.value)} aria-label="Status">
          <option value="">Todos os status</option>
          <option value="problem">Com problema</option>
          {(['Up', 'Degraded', 'Down', 'Unreachable', 'Unknown'] as DeviceStatus[]).map((s) => <option key={s} value={s}>{DEVICE_STATUS_LABELS[s]}</option>)}
        </select>
        <div className="search-input">
          <Icon name="search" size={16} />
          <input value={text} onChange={(e) => setFilter('q', e.target.value)} placeholder="Buscar por nome, IP, setor, filial…" aria-label="Buscar equipamento" type="search" />
        </div>
        <span className="muted filters-count">{filtered.length} de {devices.data?.length ?? 0}</span>
      </div>

      {bulkMsg && <div className={`alert alert-${bulkMsg.tone}`} role="status"><Icon name={bulkMsg.tone === 'ok' ? 'checkCircle' : 'alert'} size={16} /><span>{bulkMsg.text}</span></div>}
      {devices.error && <ErrorBox error={devices.error} onRetry={devices.reload} />}
      {devices.loading && !devices.data && <Loading />}
      {noSites && (
        <EmptyState
          icon="building"
          title="Cadastre uma filial primeiro"
          action={<Link className="btn btn-primary" to="/cadastro/unidades"><Icon name="building" size={16} /> Ir para Filiais</Link>}
        >
          Cada equipamento pertence a uma filial (matriz ou filial). Você também pode <Link to="/cadastro/importar-planilha">importar uma planilha</Link> (cria as filiais) ou <Link to="/cadastro/importar-zabbix">importar tudo do Zabbix</Link>.
        </EmptyState>
      )}
      {devices.data && devices.data.length > 0 && (
        <div className="table-wrap">
          <table className="table cards-sm devices-table">
            <thead>
              <tr><th className="cell-check"><input type="checkbox" checked={allVisibleSelected} onChange={(e) => toggleAll(e.target.checked)} aria-label="Selecionar todos os equipamentos da lista" /></th><th>Monitorar</th><th>Status</th><th>Equipamento</th><th>IP</th><th>Filial / Setor</th><th>Categoria</th><th title="Sistema operacional (coletor instalado no computador)">SO</th><th title="Atualizações pendentes de Windows, Office, drivers e programas">Atualizações</th>{remoteOn && <th title="Acessar a tela do computador pelo navegador">Acesso remoto</th>}<th>Motivo / latência</th><th><span className="sr-only">Ações</span></th></tr>
            </thead>
            <tbody>
              {filtered.map((d) => (
                <tr key={d.id} className={d.enabled && d.monitored !== false ? '' : 'row-disabled'}>
                  <td className="cell-check"><input type="checkbox" checked={selected.has(d.id)} onChange={(e) => toggleOne(d.id, e.target.checked)} aria-label={`Selecionar ${d.name}`} /></td>
                  <td data-label="Monitorar" className="cell-switch"><Switch checked={d.enabled} label={`Monitorar ${d.name}`} onChange={(v) => toggleEnabled(d, v)} /></td>
                  <td>{d.enabled ? <StatusBadge status={d.status} off={d.mayBeOff} /> : <span className="badge tone-unknown">Pausado</span>}</td>
                  <td>
                    <span className="strong">{d.name}</span>
                    {d.isCritical && <span className="tag tag-critical">CRÍTICO</span>}
                    {d.isGateway && <span className="tag tag-info" title={providerName(d.linkProviderId) ?? undefined}>{linkTag(d.linkRole)}</span>}
                    {rowError?.id === d.id && <div className="inline-error" role="alert">{rowError.msg}</div>}
                    {d.enabled && d.monitored === false && <span className="tag tag-muted" title="Tipo ou grupo desligado em Configurações → O que monitorar">não monitorado</span>}
                  </td>
                  <td className="mono" data-label="IP">{d.ip}</td>
                  <td data-label="Filial">{d.siteName}{d.sector && <span className="muted"> · {d.sector}</span>}</td>
                  <td data-label="Categoria">
                    {groupName(d.groupId) ?? CATEGORY_LABELS[d.category]}
                    {groupName(d.groupId) && <span className="muted small"> · {CATEGORY_LABELS[d.category]}</span>}
                  </td>
                  <td data-label="SO" className="cell-os" title={d.inventory?.osBuild ?? undefined}>
                    {d.inventory?.os ?? <span className="muted">—</span>}
                  </td>
                  <td data-label="Atualizações">
                    {(() => {
                      const c = updatesCell(d.inventory, now);
                      return d.inventory
                        ? <Link to={`/cadastro/equipamentos/${d.id}/atualizacoes`} className={`updates-link tone-text-${c.tone}`} title={c.hint}>{c.text}</Link>
                        : <span className="muted" title={c.hint}>—</span>;
                    })()}
                  </td>
                  {remoteOn && (
                    <td data-label="Acesso remoto">
                      {(() => {
                        const c = remoteCell(d.category, d.remote, now, remoteStatus.data?.problem);
                        if (c.kind === 'connect') return (
                          <div className="remote-cell">
                            <button className="btn btn-go btn-sm" disabled={connecting === d.id} onClick={() => connect(d)}
                              aria-label={`Conectar em ${d.name}`}>
                              <Icon name="externalLink" size={14} /> {connecting === d.id ? 'Abrindo…' : 'Conectar'}
                            </button>
                            <span className="muted small"><span className="dot dot-ok" /> {c.text}</span>
                          </div>);
                        if (c.kind === 'inuse') return <span className="tone-text-warn small strong"><Icon name="eye" size={14} /> {c.text}</span>;
                        if (c.kind === 'offline') return <span className="muted small"><span className="dot dot-off" /> {c.text}</span>;
                        return <span className="muted small">{c.text}</span>;
                      })()}
                    </td>
                  )}
                  <td className={d.enabled && d.reason && d.status !== 'Up' ? `reason-cell tone-text-${d.status === 'Down' ? 'down' : d.status === 'Degraded' ? 'warn' : 'unknown'}` : 'muted'}>
                    {!d.enabled ? 'Monitoramento pausado' : d.reason ?? (d.latencyMs != null ? `${Math.round(d.latencyMs)} ms` : '')}
                  </td>
                  <td className="row-actions">
                    <button className="icon-btn" title="Editar" aria-label={`Editar ${d.name}`} onClick={() => setEditing(d)}><Icon name="edit" size={16} /></button>
                    <button className="icon-btn danger" title="Excluir" aria-label={`Excluir ${d.name}`} onClick={() => remove(d)}><Icon name="trash" size={16} /></button>
                  </td>
                </tr>
              ))}
              {filtered.length === 0 && (
                <tr><td colSpan={remoteOn ? 12 : 11} className="muted center">
                  Nenhum equipamento com esses filtros.{' '}
                  <button className="btn-link" onClick={() => setParams(new URLSearchParams(), { replace: true })}>Limpar filtros</button>
                </td></tr>
              )}
            </tbody>
          </table>
        </div>
      )}
      {selectedVisible.length > 0 && (
        <div className="sticky-actions">
          <span className="muted">
            {selectedVisible.length} {selectedVisible.length === 1 ? 'selecionado' : 'selecionados'} ·{' '}
            <button className="btn-link small" onClick={() => setSelected(new Set())}>Limpar seleção</button>
          </span>
          <span className="bulk-type">
            <TypePicker value={bulkKind} onChange={setBulkKind} groups={groups} placeholder="Mudar tipo para…" label="Mudar o tipo dos selecionados" />
            <button className="btn btn-primary" onClick={applyType} disabled={!bulkKind || bulkBusy}>
              {bulkBusy ? 'Alterando…' : 'Mudar tipo'}
            </button>
          </span>
        </div>
      )}
      {devices.data && devices.data.length === 0 && !noSites && (
        <EmptyState
          icon="server"
          title="Nenhum equipamento cadastrado"
          action={<>
            <button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Cadastrar o primeiro equipamento</button>
            <Link className="btn btn-secondary" to="/cadastro/importar-planilha"><Icon name="upload" size={16} /> Importar planilha</Link>
            <Link className="btn btn-secondary" to="/cadastro/importar-zabbix"><Icon name="download" size={16} /> Importar do Zabbix</Link>
          </>}
        >
          Cadastre o link, o roteador/firewall, switches, impressoras, ramais… Basta o <b>nome</b> e o <b>IP</b>; o resto já vem preenchido.
        </EmptyState>
      )}

      {editing && sites.data && (
        <DeviceForm
          device={editing === 'new' ? null : editing}
          sites={sites.data}
          allDevices={devices.data ?? []}
          groups={groups}
          defaultSiteId={siteId || undefined}
          prefill={editing === 'new' ? prefill : undefined}
          onClose={() => { setEditing(null); setPrefill(undefined); }}
          onSaved={(keepOpen) => { if (!keepOpen) setEditing(null); setPrefill(undefined); void devices.reload(); void providers.reload(); }}
        />
      )}
    </div>
  );
}

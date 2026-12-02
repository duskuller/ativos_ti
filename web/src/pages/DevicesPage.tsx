// Cadastro de equipamentos com filtros e formulário amigável.
import { useEffect, useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, errorMessage, type DeviceDto, type DeviceStatus } from '../api';
import { DeviceForm } from '../components/DeviceForm';
import { Icon } from '../components/Icon';
import { StatusBadge } from '../components/StatusBadge';
import { EmptyState, ErrorBox, Loading, PageHeader } from '../components/ui';
import { CATEGORY_LABELS, CATEGORY_ORDER, DEVICE_STATUS_LABELS } from '../lib/labels';
import { useAsync } from '../lib/useAsync';

export function DevicesPage() {
  const [params, setParams] = useSearchParams();
  const devices = useAsync(() => api.devices.list());
  const sites = useAsync(() => api.sites.list());
  const groupsRes = useAsync(() => api.groups.get().catch(() => null));
  const groups = groupsRes.data?.custom ?? [];
  const groupName = (id: string | null) => (id ? groups.find((g) => g.id === id)?.name ?? null : null);
  const [editing, setEditing] = useState<DeviceDto | 'new' | null>(null);

  const siteId = params.get('unidade') ?? '';
  const category = params.get('categoria') ?? '';
  const status = params.get('status') ?? '';
  const text = params.get('q') ?? '';

  // "?novo=1" (vindo do cadastro de loja / primeiros passos) já abre o formulário.
  useEffect(() => {
    if (params.get('novo') === '1' && sites.data && sites.data.length > 0) {
      setEditing('new');
      const p = new URLSearchParams(params);
      p.delete('novo');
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
        actions={<button className="btn btn-primary" onClick={() => setEditing('new')} disabled={!!noSites}><Icon name="plus" size={16} /> Novo equipamento</button>}
      />

      <div className="filters">
        <select value={siteId} onChange={(e) => setFilter('unidade', e.target.value)} aria-label="Loja">
          <option value="">Todas as lojas</option>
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
          <input value={text} onChange={(e) => setFilter('q', e.target.value)} placeholder="Buscar por nome, IP, setor, loja…" aria-label="Buscar equipamento" type="search" />
        </div>
        <span className="muted filters-count">{filtered.length} de {devices.data?.length ?? 0}</span>
      </div>

      {devices.error && <ErrorBox error={devices.error} onRetry={devices.reload} />}
      {devices.loading && !devices.data && <Loading />}
      {noSites && (
        <EmptyState
          icon="building"
          title="Cadastre uma loja primeiro"
          action={<Link className="btn btn-primary" to="/cadastro/unidades"><Icon name="building" size={16} /> Ir para Lojas</Link>}
        >
          Cada equipamento pertence a uma loja (matriz ou filial). Você também pode <Link to="/cadastro/importar-zabbix">importar tudo do Zabbix</Link>.
        </EmptyState>
      )}
      {devices.data && devices.data.length > 0 && (
        <div className="table-wrap">
          <table className="table cards-sm">
            <thead>
              <tr><th>Status</th><th>Equipamento</th><th>IP</th><th>Loja / Setor</th><th>Categoria</th><th>Motivo / latência</th><th><span className="sr-only">Ações</span></th></tr>
            </thead>
            <tbody>
              {filtered.map((d) => (
                <tr key={d.id} className={d.enabled && d.monitored !== false ? '' : 'row-disabled'}>
                  <td><StatusBadge status={d.status} /></td>
                  <td>
                    <span className="strong">{d.name}</span>
                    {d.isCritical && <span className="tag tag-critical">CRÍTICO</span>}
                    {d.isGateway && <span className="tag tag-info">PORTA DE ENTRADA</span>}
                    {!d.enabled && <span className="tag">INATIVO</span>}
                    {d.enabled && d.monitored === false && <span className="tag tag-muted" title="Tipo ou grupo desligado em Configurações → O que monitorar">não monitorado</span>}
                  </td>
                  <td className="mono" data-label="IP">{d.ip}</td>
                  <td data-label="Loja">{d.siteName}{d.sector && <span className="muted"> · {d.sector}</span>}</td>
                  <td data-label="Categoria">
                    {groupName(d.groupId) ?? CATEGORY_LABELS[d.category]}
                    {groupName(d.groupId) && <span className="muted small"> · {CATEGORY_LABELS[d.category]}</span>}
                  </td>
                  <td className={d.reason && d.status !== 'Up' ? `reason-cell tone-text-${d.status === 'Down' ? 'down' : d.status === 'Degraded' ? 'warn' : 'unknown'}` : 'muted'}>
                    {d.reason ?? (d.latencyMs != null ? `${Math.round(d.latencyMs)} ms` : '')}
                  </td>
                  <td className="row-actions">
                    <button className="icon-btn" title="Editar" aria-label={`Editar ${d.name}`} onClick={() => setEditing(d)}><Icon name="edit" size={16} /></button>
                    <button className="icon-btn danger" title="Excluir" aria-label={`Excluir ${d.name}`} onClick={() => remove(d)}><Icon name="trash" size={16} /></button>
                  </td>
                </tr>
              ))}
              {filtered.length === 0 && (
                <tr><td colSpan={7} className="muted center">
                  Nenhum equipamento com esses filtros.{' '}
                  <button className="btn-link" onClick={() => setParams(new URLSearchParams(), { replace: true })}>Limpar filtros</button>
                </td></tr>
              )}
            </tbody>
          </table>
        </div>
      )}
      {devices.data && devices.data.length === 0 && !noSites && (
        <EmptyState
          icon="server"
          title="Nenhum equipamento cadastrado"
          action={<>
            <button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Cadastrar o primeiro equipamento</button>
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
          onClose={() => setEditing(null)}
          onSaved={(keepOpen) => { if (!keepOpen) setEditing(null); void devices.reload(); }}
        />
      )}
    </div>
  );
}

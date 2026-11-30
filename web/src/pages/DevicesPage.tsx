// Cadastro de equipamentos com filtros e formulário amigável.
import { useMemo, useState } from 'react';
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
  const [editing, setEditing] = useState<DeviceDto | 'new' | null>(null);

  const siteId = params.get('unidade') ?? '';
  const category = params.get('categoria') ?? '';
  const status = params.get('status') ?? '';
  const text = params.get('q') ?? '';

  function setFilter(key: string, value: string) {
    const p = new URLSearchParams(params);
    if (value) p.set(key, value); else p.delete(key);
    setParams(p, { replace: true });
  }

  const filtered = useMemo(() => {
    const t = text.trim().toLowerCase();
    return (devices.data ?? [])
      .filter((d) => !siteId || d.siteId === siteId)
      .filter((d) => !category || d.category === category)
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
        <select value={siteId} onChange={(e) => setFilter('unidade', e.target.value)} aria-label="Unidade">
          <option value="">Todas as unidades</option>
          {(sites.data ?? []).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
        </select>
        <select value={category} onChange={(e) => setFilter('categoria', e.target.value)} aria-label="Categoria">
          <option value="">Todas as categorias</option>
          {CATEGORY_ORDER.map((c) => <option key={c} value={c}>{CATEGORY_LABELS[c]}</option>)}
        </select>
        <select value={status} onChange={(e) => setFilter('status', e.target.value)} aria-label="Status">
          <option value="">Todos os status</option>
          <option value="problem">Com problema</option>
          {(['Up', 'Degraded', 'Down', 'Unreachable', 'Unknown'] as DeviceStatus[]).map((s) => <option key={s} value={s}>{DEVICE_STATUS_LABELS[s]}</option>)}
        </select>
        <div className="search-input">
          <Icon name="search" size={16} />
          <input value={text} onChange={(e) => setFilter('q', e.target.value)} placeholder="Buscar por nome, IP, setor…" />
        </div>
        <span className="muted filters-count">{filtered.length} de {devices.data?.length ?? 0}</span>
      </div>

      {devices.error && <ErrorBox error={devices.error} onRetry={devices.reload} />}
      {devices.loading && !devices.data && <Loading />}
      {noSites && (
        <EmptyState icon="building" title="Cadastre uma unidade primeiro">
          Os equipamentos pertencem a uma unidade. <Link to="/cadastro/unidades">Cadastrar unidades</Link> ou <Link to="/cadastro/importar-zabbix">importar do Zabbix</Link>.
        </EmptyState>
      )}
      {devices.data && devices.data.length > 0 && (
        <div className="table-wrap">
          <table className="table">
            <thead>
              <tr><th>Status</th><th>Equipamento</th><th>IP</th><th>Unidade / Setor</th><th>Categoria</th><th>Motivo</th><th /></tr>
            </thead>
            <tbody>
              {filtered.map((d) => (
                <tr key={d.id} className={d.enabled ? '' : 'row-disabled'}>
                  <td><StatusBadge status={d.status} /></td>
                  <td>
                    <span className="strong">{d.name}</span>
                    {d.isCritical && <span className="tag tag-critical">CRÍTICO</span>}
                    {d.isGateway && <span className="tag tag-info">PORTA DE ENTRADA</span>}
                    {!d.enabled && <span className="tag">INATIVO</span>}
                  </td>
                  <td className="mono">{d.ip}</td>
                  <td>{d.siteName}{d.sector && <span className="muted"> · {d.sector}</span>}</td>
                  <td>{CATEGORY_LABELS[d.category]}</td>
                  <td className="muted">{d.reason ?? (d.latencyMs != null ? `${Math.round(d.latencyMs)} ms` : '')}</td>
                  <td className="row-actions">
                    <button className="icon-btn" title="Editar" onClick={() => setEditing(d)}><Icon name="edit" size={16} /></button>
                    <button className="icon-btn danger" title="Excluir" onClick={() => remove(d)}><Icon name="trash" size={16} /></button>
                  </td>
                </tr>
              ))}
              {filtered.length === 0 && (
                <tr><td colSpan={7} className="muted center">Nenhum equipamento com esses filtros.</td></tr>
              )}
            </tbody>
          </table>
        </div>
      )}
      {devices.data && devices.data.length === 0 && !noSites && (
        <EmptyState icon="server" title="Nenhum equipamento cadastrado">
          Clique em <b>Novo equipamento</b> ou <Link to="/cadastro/importar-zabbix">importe do Zabbix</Link>.
        </EmptyState>
      )}

      {editing && sites.data && (
        <DeviceForm
          device={editing === 'new' ? null : editing}
          sites={sites.data}
          allDevices={devices.data ?? []}
          defaultSiteId={siteId || undefined}
          onClose={() => setEditing(null)}
          onSaved={() => { setEditing(null); void devices.reload(); }}
        />
      )}
    </div>
  );
}

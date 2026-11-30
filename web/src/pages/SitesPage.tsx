// Cadastro de unidades (filiais/matriz) com geolocalização por endereço/CEP ou clique no mapa.
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type DeviceDto, type GeocodeResult, type SiteDto, type SiteInput } from '../api';
import { Icon } from '../components/Icon';
import { LocationPicker } from '../components/map/LocationPicker';
import { Check, Drawer, EmptyState, ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { useAsync } from '../lib/useAsync';

export function SitesPage() {
  const { data: sites, error, loading, reload } = useAsync(() => api.sites.list());
  const [editing, setEditing] = useState<SiteDto | 'new' | null>(null);

  async function remove(s: SiteDto) {
    if (!confirm(`Excluir a unidade "${s.name}"? Os equipamentos dela também serão removidos.`)) return;
    try {
      await api.sites.remove(s.id);
      await reload();
    } catch (e) {
      alert(errorMessage(e));
    }
  }

  return (
    <div className="page">
      <PageHeader
        title="Unidades"
        subtitle="Matriz e filiais que aparecem no mapa."
        actions={<button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Nova unidade</button>}
      />
      {error && <ErrorBox error={error} onRetry={reload} />}
      {loading && !sites && <Loading />}
      {sites && sites.length === 0 && (
        <EmptyState icon="building" title="Nenhuma unidade cadastrada">
          Cadastre a matriz e as filiais, ou <Link to="/cadastro/importar-zabbix">importe do Zabbix</Link>.
        </EmptyState>
      )}
      {sites && sites.length > 0 && (
        <div className="table-wrap">
          <table className="table">
            <thead>
              <tr><th>Unidade</th><th>Cidade / UF</th><th>Localização</th><th className="num">Equipamentos</th><th /></tr>
            </thead>
            <tbody>
              {[...sites].sort((a, b) => Number(b.isHeadquarters) - Number(a.isHeadquarters) || a.name.localeCompare(b.name)).map((s) => (
                <tr key={s.id}>
                  <td>
                    <Link to={`/unidades/${s.id}`} className="strong-link">{s.name}</Link>
                    {s.isHeadquarters && <span className="tag tag-info">MATRIZ</span>}
                  </td>
                  <td>{[s.city, s.state].filter(Boolean).join(' / ') || <span className="muted">—</span>}</td>
                  <td>
                    {s.latitude != null && s.longitude != null
                      ? <span className="ok-text"><Icon name="pin" size={14} /> No mapa</span>
                      : <span className="warn-text"><Icon name="alert" size={14} /> Sem localização</span>}
                  </td>
                  <td className="num">{s.deviceCount}</td>
                  <td className="row-actions">
                    <button className="icon-btn" title="Editar" onClick={() => setEditing(s)}><Icon name="edit" size={16} /></button>
                    <button className="icon-btn danger" title="Excluir" onClick={() => remove(s)}><Icon name="trash" size={16} /></button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {editing && (
        <SiteForm
          site={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)}
          onSaved={() => { setEditing(null); void reload(); }}
        />
      )}
    </div>
  );
}

function SiteForm({ site, onClose, onSaved }: { site: SiteDto | null; onClose: () => void; onSaved: () => void }) {
  const [form, setForm] = useState<SiteInput>(() => ({
    name: site?.name ?? '',
    city: site?.city ?? '',
    state: site?.state ?? '',
    address: site?.address ?? '',
    latitude: site?.latitude ?? null,
    longitude: site?.longitude ?? null,
    isHeadquarters: site?.isHeadquarters ?? false,
    gatewayDeviceId: site?.gatewayDeviceId ?? null,
  }));
  const [query, setQuery] = useState(site?.address ?? '');
  const [results, setResults] = useState<GeocodeResult[] | null>(null);
  const [searching, setSearching] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const devices = useAsync<DeviceDto[]>(() => (site ? api.devices.list(site.id) : Promise.resolve([])), [site?.id]);

  const set = <K extends keyof SiteInput>(k: K, v: SiteInput[K]) => setForm((f) => ({ ...f, [k]: v }));

  async function locate() {
    if (!query.trim()) return;
    setSearching(true);
    setError(null);
    try {
      const r = await api.geocode(query.trim());
      setResults(r);
      if (r.length === 1) pick(r[0]);
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setSearching(false);
    }
  }

  function pick(r: GeocodeResult) {
    setForm((f) => ({ ...f, latitude: r.lat, longitude: r.lon, address: f.address || r.label }));
    setResults(null);
  }

  async function save() {
    if (!form.name.trim()) { setError('Informe o nome da unidade.'); return; }
    setSaving(true);
    setError(null);
    const body: SiteInput = {
      ...form,
      name: form.name.trim(),
      city: form.city?.trim() || null,
      state: form.state?.trim().toUpperCase() || null,
      address: form.address?.trim() || null,
    };
    try {
      if (site) await api.sites.update(site.id, body);
      else await api.sites.create(body);
      onSaved();
    } catch (e) {
      setError(errorMessage(e));
      setSaving(false);
    }
  }

  return (
    <Drawer
      title={site ? `Editar ${site.name}` : 'Nova unidade'}
      onClose={onClose}
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
        <button className="btn btn-primary" onClick={save} disabled={saving}>{saving ? 'Salvando…' : 'Salvar'}</button>
      </>}
    >
      <Field label="Nome da unidade">
        <input value={form.name} onChange={(e) => set('name', e.target.value)} placeholder="Ex.: Filial Recife" autoFocus />
      </Field>
      <div className="grid-2">
        <Field label="Cidade"><input value={form.city ?? ''} onChange={(e) => set('city', e.target.value)} /></Field>
        <Field label="UF"><input value={form.state ?? ''} maxLength={2} onChange={(e) => set('state', e.target.value)} placeholder="PE" /></Field>
      </div>
      <Check label="É a matriz" help="As linhas do mapa saem da matriz para cada filial." checked={form.isHeadquarters} onChange={(v) => set('isHeadquarters', v)} />

      <h3 className="section-title">Localização no mapa</h3>
      <Field label="Endereço ou CEP">
        <div className="input-row">
          <input
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); void locate(); } }}
            placeholder="Ex.: 50030-230 ou Av. Boa Viagem, 1000, Recife"
          />
          <button type="button" className="btn btn-secondary" onClick={locate} disabled={searching}>
            <Icon name="search" size={16} /> {searching ? 'Buscando…' : 'Localizar'}
          </button>
        </div>
      </Field>
      {results && (
        <div className="geo-results">
          {results.length === 0 && <div className="muted">Nada encontrado. Tente outro endereço ou clique no mapa.</div>}
          {results.map((r, i) => (
            <button type="button" key={i} className="geo-result" onClick={() => pick(r)}>
              <Icon name="pin" size={14} /> {r.label}
            </button>
          ))}
        </div>
      )}
      <LocationPicker lat={form.latitude ?? null} lon={form.longitude ?? null} onPick={(lat, lon) => setForm((f) => ({ ...f, latitude: lat, longitude: lon }))} />
      <div className="coords muted">
        {form.latitude != null && form.longitude != null
          ? <>Lat {form.latitude.toFixed(5)}, Lon {form.longitude.toFixed(5)} <button type="button" className="btn btn-link" onClick={() => setForm((f) => ({ ...f, latitude: null, longitude: null }))}>limpar</button></>
          : 'Sem localização definida.'}
      </div>

      <h3 className="section-title">Porta de entrada</h3>
      <Field
        label="Porta de entrada (link/roteador)"
        help="Se este equipamento cair, a unidade aparece como LINK FORA e os demais ficam cinza (sem acesso), gerando um aviso só."
      >
        <select value={form.gatewayDeviceId ?? ''} onChange={(e) => set('gatewayDeviceId', e.target.value || null)} disabled={!site}>
          <option value="">{site ? '— Nenhum —' : 'Salve a unidade e cadastre os equipamentos primeiro'}</option>
          {(devices.data ?? []).map((d) => <option key={d.id} value={d.id}>{d.name} ({d.ip})</option>)}
        </select>
      </Field>

      {error && <div className="alert alert-down">{error}</div>}
    </Drawer>
  );
}

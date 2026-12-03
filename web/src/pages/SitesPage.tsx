// Cadastro de filiais (filiais/matriz) com geolocalização por endereço/CEP ou clique no mapa.
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type DeviceDto, type GeocodeResult, type SiteDto, type SiteInput } from '../api';
import { Icon } from '../components/Icon';
import { LocationPicker } from '../components/map/LocationPicker';
import { Check, Drawer, EmptyState, ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { useAsync } from '../lib/useAsync';

export function SitesPage() {
  const { data: sites, error, loading, reload } = useAsync(() => api.sites.list());
  const devices = useAsync(() => api.devices.list());
  const [editing, setEditing] = useState<SiteDto | 'new' | null>(null);
  const [created, setCreated] = useState<SiteDto | null>(null);
  const gatewayName = (s: SiteDto) => devices.data?.find((d) => d.id === s.gatewayDeviceId || (d.siteId === s.id && d.isGateway))?.name;

  async function remove(s: SiteDto) {
    if (!confirm(`Excluir a filial "${s.name}"? Os equipamentos dela também serão removidos.`)) return;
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
        title="Filiais"
        subtitle="Matriz e filiais que aparecem no mapa."
        actions={<button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Nova filial</button>}
      />
      {error && <ErrorBox error={error} onRetry={reload} />}
      {loading && !sites && <Loading />}
      {created && (
        <div className="alert alert-ok" role="status">
          <Icon name="checkCircle" size={16} /> Filial <b>{created.name}</b> cadastrada.
          <span>Próximo passo:</span>
          <Link className="btn btn-primary btn-sm" to={`/cadastro/equipamentos?unidade=${created.id}&novo=1`}>
            <Icon name="plus" size={14} /> Cadastrar equipamentos desta filial
          </Link>
          <button className="icon-btn" aria-label="Fechar aviso" onClick={() => setCreated(null)}><Icon name="x" size={14} /></button>
        </div>
      )}
      {sites && sites.length === 0 && (
        <EmptyState
          icon="building"
          title="Nenhuma filial cadastrada"
          action={<>
            <button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Cadastrar a primeira filial</button>
            <Link className="btn btn-secondary" to="/cadastro/importar-zabbix"><Icon name="download" size={16} /> Importar do Zabbix</Link>
          </>}
        >
          Comece pela <b>matriz</b> e depois cadastre as filiais. Cada filial vira um ponto no mapa.
        </EmptyState>
      )}
      {sites && sites.length > 0 && (
        <div className="table-wrap">
          <table className="table">
            <thead>
              <tr><th>Filial</th><th>Cidade / UF</th><th>Localização</th><th>Porta de entrada</th><th className="num">Equipamentos</th><th><span className="sr-only">Ações</span></th></tr>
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
                  <td>
                    {gatewayName(s)
                      ? <span>{gatewayName(s)}</span>
                      : s.deviceCount > 0
                        ? <button className="btn-link warn-text" onClick={() => setEditing(s)} title="Sem porta de entrada, uma queda de link vira vários avisos soltos"><Icon name="alert" size={14} /> Definir</button>
                        : <span className="muted">—</span>}
                  </td>
                  <td className="num">
                    {s.deviceCount > 0
                      ? <Link to={`/cadastro/equipamentos?unidade=${s.id}`}>{s.deviceCount}</Link>
                      : <Link to={`/cadastro/equipamentos?unidade=${s.id}&novo=1`} className="small">+ cadastrar</Link>}
                  </td>
                  <td className="row-actions">
                    <button className="icon-btn" title="Editar" aria-label={`Editar ${s.name}`} onClick={() => setEditing(s)}><Icon name="edit" size={16} /></button>
                    <button className="icon-btn danger" title="Excluir" aria-label={`Excluir ${s.name}`} onClick={() => remove(s)}><Icon name="trash" size={16} /></button>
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
          isFirst={(sites?.length ?? 0) === 0}
          onClose={() => setEditing(null)}
          onSaved={(saved, isNew) => { setEditing(null); if (isNew) setCreated(saved); void reload(); void devices.reload(); }}
        />
      )}
    </div>
  );
}

function SiteForm({ site, isFirst, onClose, onSaved }: {
  site: SiteDto | null; isFirst: boolean; onClose: () => void; onSaved: (s: SiteDto, isNew: boolean) => void;
}) {
  const [form, setForm] = useState<SiteInput>(() => ({
    name: site?.name ?? '',
    city: site?.city ?? '',
    state: site?.state ?? '',
    address: site?.address ?? '',
    latitude: site?.latitude ?? null,
    longitude: site?.longitude ?? null,
    isHeadquarters: site?.isHeadquarters ?? isFirst, // a primeira filial costuma ser a matriz
    gatewayDeviceId: site?.gatewayDeviceId ?? null,
    linkProvider: site?.linkProvider ?? '',
  }));
  const [query, setQuery] = useState(site?.address ?? '');
  const [results, setResults] = useState<GeocodeResult[] | null>(null);
  const [searching, setSearching] = useState(false);
  const [geoFail, setGeoFail] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const devices = useAsync<DeviceDto[]>(() => (site ? api.devices.list(site.id) : Promise.resolve([])), [site?.id]);

  const set = <K extends keyof SiteInput>(k: K, v: SiteInput[K]) => { setForm((f) => ({ ...f, [k]: v })); setError(null); };

  async function locate() {
    if (!query.trim()) return;
    setSearching(true);
    setGeoFail(false);
    setResults(null);
    try {
      const r = await api.geocode(query.trim());
      if (r.length === 0) setGeoFail(true);
      else if (r.length === 1) pick(r[0]);
      else setResults(r);
    } catch {
      // Sem internet no servidor, serviço fora etc.: o caminho alternativo é clicar no mapa.
      setGeoFail(true);
    } finally {
      setSearching(false);
    }
  }

  function pick(r: GeocodeResult) {
    setForm((f) => ({ ...f, latitude: r.lat, longitude: r.lon, address: f.address || r.label }));
    setResults(null);
    setGeoFail(false);
  }

  async function save() {
    if (!form.name.trim()) { setError('Informe o nome da filial (ex.: Filial Recife).'); return; }
    setSaving(true);
    setError(null);
    const body: SiteInput = {
      ...form,
      name: form.name.trim(),
      city: form.city?.trim() || null,
      state: form.state?.trim().toUpperCase() || null,
      address: form.address?.trim() || null,
      linkProvider: form.linkProvider?.trim() || null,
    };
    try {
      const saved = site ? await api.sites.update(site.id, body) : await api.sites.create(body);
      onSaved(saved, !site);
    } catch (e) {
      setError(errorMessage(e));
      setSaving(false);
    }
  }

  return (
    <Drawer
      title={site ? `Editar ${site.name}` : 'Nova filial'}
      onClose={onClose}
      error={error}
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
        <button className="btn btn-primary" onClick={save} disabled={saving}>{saving ? 'Salvando…' : 'Salvar'}</button>
      </>}
    >
      <Field label="Nome da filial *">
        <input value={form.name} onChange={(e) => set('name', e.target.value)} placeholder="Ex.: Filial Recife" maxLength={40} autoFocus />
      </Field>
      <div className="grid-2">
        <Field label="Cidade"><input value={form.city ?? ''} onChange={(e) => set('city', e.target.value)} /></Field>
        <Field label="UF"><input value={form.state ?? ''} maxLength={2} onChange={(e) => set('state', e.target.value.toUpperCase())} placeholder="PE" /></Field>
      </div>
      <Check label="É a matriz" help="As linhas do mapa saem da matriz para cada filial." checked={form.isHeadquarters} onChange={(v) => set('isHeadquarters', v)} />

      <h3 className="section-title">Localização no mapa</h3>
      <p className="help section-help">Digite o CEP ou endereço e clique em <b>Localizar</b> — ou simplesmente <b>clique no mapa</b> no local da filial.</p>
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
      {geoFail && (
        <div className="alert alert-warn" role="status">
          <Icon name="pin" size={16} />
          <span>Não encontramos esse endereço automaticamente. <b>Sem problema: clique no mapa abaixo</b>, no ponto da cidade da filial (dá para dar zoom com a roda do mouse). A posição não precisa ser exata.</span>
        </div>
      )}
      {results && (
        <div className="geo-results">
          <div className="small muted">Escolha o resultado certo:</div>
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
          : <span className="warn-text">Sem localização: a filial não aparece no mapa até você marcar o ponto.</span>}
      </div>

      <h3 className="section-title">Porta de entrada</h3>
      <Field
        label="Porta de entrada (link/roteador)"
        help={site
          ? 'Se este equipamento cair, a filial aparece como LINK FORA e os demais ficam cinza (sem acesso), gerando um aviso só.'
          : 'Depois de salvar, cadastre os equipamentos da filial e volte aqui para escolher qual é o link/roteador (ou marque "Porta de entrada" no cadastro do equipamento).'}
      >
        <select value={form.gatewayDeviceId ?? ''} onChange={(e) => set('gatewayDeviceId', e.target.value || null)} disabled={!site}>
          <option value="">{site ? (devices.data?.length ? '— Nenhum —' : '— Nenhum equipamento nesta filial ainda —') : 'Disponível depois de salvar'}</option>
          {(devices.data ?? []).map((d) => <option key={d.id} value={d.id}>{d.name} ({d.ip})</option>)}
        </select>
      </Field>
      <Field label="Operadora do link" help="Opcional. Ex.: Claro, Vivo, Oi. Usado no relatório de SLA para mostrar a disponibilidade de cada operadora.">
        <input value={form.linkProvider ?? ''} onChange={(e) => set('linkProvider', e.target.value)} placeholder="Ex.: Claro" maxLength={60} />
      </Field>

    </Drawer>
  );
}

// Cadastro de filiais (filiais/matriz) com geolocalização por endereço/CEP ou clique no mapa.
import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { api, ApiError, errorMessage, type CepInfo, type DeviceDto, type GeocodeResult, type ProviderDto, type SiteDto, type SiteInput } from '../api';
import { ExportMenu } from '../components/ExportMenu';
import { Icon } from '../components/Icon';
import { LocationPicker } from '../components/map/LocationPicker';
import { StatusBadge } from '../components/StatusBadge';
import { Check, Drawer, EmptyState, ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { exportSheets, yesNo, type Sheet } from '../lib/exportFile';
import { linkSummary, providerLookup, sortLinks } from '../lib/labels';
import { browserCep, browserGeocode } from '../lib/browserGeocode';
import { useAsync } from '../lib/useAsync';

export function SitesPage() {
  const { data: sites, error, loading, reload } = useAsync(() => api.sites.list());
  const devices = useAsync(() => api.devices.list());
  const [editing, setEditing] = useState<SiteDto | 'new' | null>(null);
  const [created, setCreated] = useState<SiteDto | null>(null);
  const providers = useAsync(() => api.providers.list());
  const providerName = providerLookup(providers.data);
  /** Links da filial (equipamentos marcados como "Link da filial"). */
  const linksOf = (s: SiteDto) => (devices.data ?? []).filter((d) => d.siteId === s.id && d.isGateway);
  /** "Vivo + Claro" (operadoras dos links, principal primeiro, sem repetir). */
  const providerNames = (s: SiteDto) => [...new Set(sortLinks(linksOf(s)).map((d) => providerName(d.linkProviderId)).filter((n): n is string => !!n))].join(' + ');

  /** Planilha das filiais (com os links de cada uma). */
  function sheet(): Sheet {
    const list = [...(sites ?? [])].sort((a, b) => Number(b.isHeadquarters) - Number(a.isHeadquarters) || a.name.localeCompare(b.name));
    return {
      name: 'Filiais',
      headers: ['Filial', 'Matriz', 'Cidade', 'UF', 'Endereço', 'Latitude', 'Longitude', 'Equipamentos', 'Operadoras', 'Links'],
      rows: list.map((s) => [s.name, yesNo(s.isHeadquarters), s.city, s.state, s.address, s.latitude, s.longitude, s.deviceCount,
        providerNames(s) || null,
        sortLinks(linksOf(s)).map((d) => `${d.name} (${linkSummary(d, providerName(d.linkProviderId))})`).join(' | ') || null]),
    };
  }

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
        actions={<>
          <ExportMenu disabled={!sites?.length} options={[
            { label: 'Excel (.xlsx)', hint: 'Planilha com todas as filiais', run: () => exportSheets('filiais', [sheet()], 'xlsx') },
            { label: 'CSV', hint: 'Texto separado por ";" (abre no Excel)', run: () => exportSheets('filiais', [sheet()], 'csv') },
          ]} />
          <button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Nova filial</button>
        </>}
      />
      {error && <ErrorBox error={error} onRetry={reload} />}
      {providers.error && <ErrorBox error={`Não foi possível carregar as operadoras: ${providers.error}`} onRetry={providers.reload} />}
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
              <tr><th>Filial</th><th>Cidade / UF</th><th>Localização</th><th>Operadoras</th><th className="num">Equipamentos</th><th><span className="sr-only">Ações</span></th></tr>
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
                  <td data-label="Operadoras">
                    {linksOf(s).length > 0
                      ? !providers.data ? <span className="muted">—</span> : (providerNames(s) || <span className="muted">{linksOf(s).length === 1 ? 'Link sem operadora' : 'Links sem operadora'}</span>)
                      : s.deviceCount > 0
                        ? <Link className="warn-text" to={`/cadastro/equipamentos?unidade=${s.id}`} title="Sem link marcado, uma queda de link vira vários avisos soltos"><Icon name="alert" size={14} /> Marcar o link</Link>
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
          <div className="table-foot muted">
            Total: <b>{sites.length}</b> {sites.length === 1 ? 'filial cadastrada' : 'filiais cadastradas'}
            {sites.some((s) => s.isHeadquarters) && <> · {sites.filter((s) => s.isHeadquarters).length === 1 ? '1 matriz' : `${sites.filter((s) => s.isHeadquarters).length} matrizes`}</>}
          </div>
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
  }));
  const [query, setQuery] = useState(site?.address ?? '');
  const [results, setResults] = useState<GeocodeResult[] | null>(null);
  const [searching, setSearching] = useState(false);
  const [geoFail, setGeoFail] = useState(false);
  /** Ponto colocado no centro da cidade (aviso para ajustar no mapa, se quiser). */
  const [approx, setApprox] = useState<string | null>(null);
  const [cepNote, setCepNote] = useState<{ ok: boolean; text: string } | null>(null);
  const lastCep = useRef<string | null>(cepDigits(site?.address ?? ''));
  const lastCepInfo = useRef<CepInfo | null>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const devices = useAsync<DeviceDto[]>(() => (site ? api.devices.list(site.id) : Promise.resolve([])), [site?.id]);
  const providers = useAsync(() => (site ? api.providers.list() : Promise.resolve([] as ProviderDto[])), [site?.id]);
  const providerName = providerLookup(providers.data);
  const links = sortLinks((devices.data ?? []).filter((d) => d.isGateway));

  const set = <K extends keyof SiteInput>(k: K, v: SiteInput[K]) => { setForm((f) => ({ ...f, [k]: v })); setError(null); };

  // CEP completo digitado: busca cidade/UF sozinho (sem precisar clicar em Localizar) e já marca o mapa.
  useEffect(() => {
    const d = cepDigits(query);
    if (!d || d === lastCep.current) return;
    const t = window.setTimeout(() => { lastCep.current = d; void fromCep(d); }, 500);
    return () => window.clearTimeout(t);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [query]);

  async function fromCep(d: string) {
    setCepNote(null);
    let c: CepInfo | null = null;
    try {
      c = await api.cep(d);
    } catch (e) {
      if (e instanceof ApiError && e.status === 404) {
        setCepNote({ ok: false, text: 'CEP não encontrado. Confira os números ou preencha a cidade e a UF.' });
        return;
      }
      // O servidor não alcançou o ViaCEP: o navegador tenta direto.
      c = await browserCep(d);
      if (!c) {
        setCepNote({ ok: false, text: 'Não foi possível consultar o CEP agora. Preencha a cidade e a UF (o ponto vai para o centro da cidade).' });
        return;
      }
    }
    const info = c;
    lastCepInfo.current = info;
    setForm((f) => ({
      ...f, city: info.city, state: info.state,
      address: f.address || [info.street, info.district, `${info.city} - ${info.state}`].filter(Boolean).join(', '),
    }));
    setCepNote({ ok: true, text: `CEP ${info.cep}: ${[info.street, info.district].filter(Boolean).join(', ') || info.city}. Cidade e UF preenchidas.` });
    void locate(d);
  }

  async function locate(q: string = query) {
    // Sem CEP/endereço: usa a cidade e a UF já preenchidas.
    if (!q.trim() && form.city?.trim() && form.state?.trim().length === 2) q = `${form.city.trim()} - ${form.state.trim()}`;
    if (!q.trim()) return;
    setSearching(true);
    setGeoFail(false);
    setApprox(null);
    setResults(null);
    try {
      let r: GeocodeResult[] = [];
      try { r = await api.geocode(q.trim()); } catch { /* servidor sem internet: o navegador tenta abaixo */ }
      // O servidor só achou o centro da cidade (ou nada): o navegador tenta o ponto exato no OpenStreetMap.
      if (r.length === 0 || (r.length === 1 && r[0].approximate)) {
        const exact = await exactFromBrowser(q.trim());
        if (exact.length > 0) r = exact;
      }
      if (r.length === 0) setGeoFail(true);
      else if (r.length === 1) pick(r[0]);
      else setResults(r);
    } finally {
      setSearching(false);
    }
  }

  /** Ponto exato pelo navegador: com CEP usa rua + cidade + UF do CEP; senão, o texto digitado. */
  async function exactFromBrowser(q: string): Promise<GeocodeResult[]> {
    const c = cepDigits(q) && lastCepInfo.current?.cep.replace('-', '') === cepDigits(q) ? lastCepInfo.current : null;
    if (c) {
      if (!c.street) return [];
      let r = await browserGeocode({ street: c.street, city: c.city, state: c.state });
      if (r.length === 0) r = await browserGeocode([c.street, c.district, c.city, c.state].filter(Boolean).join(', '));
      // Cidade/UF do CEP valem mais que as do mapa.
      return r.map((x) => ({ ...x, city: c.city, state: c.state }));
    }
    return cepDigits(q) ? [] : browserGeocode(q);
  }

  function pick(r: GeocodeResult) {
    // Cidade e UF vêm junto quando o serviço de mapas informa (preenche sozinho).
    // Centro da cidade não é endereço: não grava o rótulo no campo de endereço.
    setForm((f) => ({ ...f, latitude: r.lat, longitude: r.lon, address: f.address || (r.approximate ? f.address : r.label), city: r.city || f.city, state: r.state || f.state }));
    setResults(null);
    setGeoFail(false);
    setApprox(r.approximate ? (r.city && r.state ? `${r.city} - ${r.state}` : 'da cidade') : null);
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
        <input value={form.name} onChange={(e) => set('name', e.target.value)} placeholder="Ex.: Filial Recife" maxLength={60} autoFocus />
      </Field>
      <Field label="CEP ou endereço" help="Com o CEP completo, a cidade, a UF e o ponto no mapa são preenchidos sozinhos. Endereço: clique em Localizar.">
        <div className="input-row">
          <input
            value={query}
            onChange={(e) => { setQuery(e.target.value); setCepNote(null); }}
            onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); void locate(); } }}
            placeholder="Ex.: 49010-000 ou Av. Ivo do Prado, 500, Aracaju"
          />
          <button type="button" className="btn btn-secondary" onClick={() => void locate()} disabled={searching}>
            <Icon name="search" size={16} /> {searching ? 'Buscando…' : 'Localizar'}
          </button>
        </div>
      </Field>
      {cepNote && (
        <div className={`small ${cepNote.ok ? 'ok-text' : 'warn-text'} cep-note`} role="status">
          <Icon name={cepNote.ok ? 'checkCircle' : 'info'} size={13} /> {cepNote.text}
        </div>
      )}
      <div className="grid-2">
        <Field label="Cidade"><input value={form.city ?? ''} onChange={(e) => set('city', e.target.value)} /></Field>
        <Field label="UF"><input value={form.state ?? ''} maxLength={2} onChange={(e) => set('state', e.target.value.toUpperCase())} placeholder="PE"
          onBlur={() => { if (form.latitude == null && !searching && form.city?.trim() && form.state?.trim().length === 2) void locate(''); }} /></Field>
      </div>
      <Check label="É a matriz" help="As linhas do mapa saem da matriz para cada filial." checked={form.isHeadquarters} onChange={(v) => set('isHeadquarters', v)} />

      <h3 className="section-title">Localização no mapa</h3>
      <p className="help section-help">O ponto é marcado pelo CEP/endereço acima — ou simplesmente <b>clique no mapa</b> no local da filial.</p>
      {approx && !geoFail && (
        <div className="alert alert-ok" role="status">
          <Icon name="pin" size={16} />
          <span>Ponto marcado no <b>centro de {approx}</b> (o mapa não achou a rua). Se quiser mais exato, <b>clique no mapa</b> no local da filial — não é obrigatório.</span>
        </div>
      )}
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
      <LocationPicker lat={form.latitude ?? null} lon={form.longitude ?? null} onPick={(lat, lon) => { setApprox(null); setForm((f) => ({ ...f, latitude: lat, longitude: lon })); }} />
      <div className="coords muted">
        {form.latitude != null && form.longitude != null
          ? <>Lat {form.latitude.toFixed(5)}, Lon {form.longitude.toFixed(5)} <button type="button" className="btn btn-link" onClick={() => setForm((f) => ({ ...f, latitude: null, longitude: null }))}>limpar</button></>
          : <span className="warn-text">Sem localização: a filial não aparece no mapa até você marcar o ponto.</span>}
      </div>

      <h3 className="section-title">Links da filial</h3>
      {links.length > 0 ? (
        <ul className="link-list">
          {links.map((d) => (
            <li key={d.id}>
              <span className="link-name">{d.name}</span>
              <span className="link-meta">{linkSummary(d, providerName(d.linkProviderId))}</span>
              {d.enabled && <StatusBadge status={d.status} off={d.mayBeOff} />}
            </li>
          ))}
        </ul>
      ) : (
        <p className="muted section-help">{site && devices.loading ? 'Carregando…' : 'Nenhum link cadastrado.'}</p>
      )}
      {providers.error && links.length > 0 && <p className="help section-help warn-text"><Icon name="alert" size={13} /> Não foi possível carregar as operadoras.</p>}
      <p className="help section-help">
        <Icon name="info" size={13} /> Marque "Link da filial" no cadastro do equipamento.{' '}
        {site && <Link to={`/cadastro/equipamentos?unidade=${site.id}`}>Ir para os equipamentos desta filial</Link>}
      </p>

    </Drawer>
  );
}

/** "49010-000", "49010000" ou "49.010-000" → "49010000"; outra coisa → null. */
function cepDigits(v: string): string | null {
  const m = /^\s*(\d{2})\.?(\d{3})-?(\d{3})\s*$/.exec(v);
  return m ? m[1] + m[2] + m[3] : null;
}

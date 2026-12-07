// Importação de filiais (grupos de hosts) e equipamentos (hosts) do Zabbix 6.0, em 3 passos.
import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type DeviceCategory, type ZabbixImportRequest, type ZabbixImportResult, type ZabbixPreview } from '../api';
import { Icon } from '../components/Icon';
import { Field, PageHeader } from '../components/ui';
import { CATEGORY_LABELS, CATEGORY_ORDER } from '../lib/labels';

interface GroupSel { selected: boolean; name: string }
interface HostSel { selected: boolean; category: DeviceCategory; sector: string }

export function ZabbixImportPage() {
  const [step, setStep] = useState<1 | 2 | 3>(1);
  const [url, setUrl] = useState('');
  const [token, setToken] = useState('');
  const [preview, setPreview] = useState<ZabbixPreview | null>(null);
  const [groups, setGroups] = useState<Record<string, GroupSel>>({});
  const [hosts, setHosts] = useState<Record<string, HostSel>>({});
  const [result, setResult] = useState<ZabbixImportResult | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function loadPreview() {
    if (!url.trim() || !token.trim()) return setError('Informe a URL e o token.');
    setBusy(true);
    setError(null);
    try {
      const p = await api.zabbix.preview(url.trim(), token.trim());
      setPreview(p);
      setGroups(Object.fromEntries(p.groups.map((g) => [g.groupId, { selected: g.hostCount > 0, name: g.name }])));
      setHosts(Object.fromEntries(p.hosts.map((h) => [h.hostId, { selected: !h.alreadyImported, category: h.suggestedCategory, sector: '' }])));
      setStep(2);
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  // Cada host aparece sob o primeiro grupo dele (um host vira um equipamento só).
  const hostsByGroup = useMemo(() => {
    const map: Record<string, ZabbixPreview['hosts']> = {};
    if (!preview) return map;
    const order = preview.groups.map((g) => g.groupId);
    for (const h of preview.hosts) {
      const gid = order.find((id) => h.groupIds.includes(id));
      if (gid) (map[gid] ??= []).push(h);
    }
    return map;
  }, [preview]);

  const request: ZabbixImportRequest | null = useMemo(() => {
    if (!preview) return null;
    const sites = preview.groups
      .filter((g) => groups[g.groupId]?.selected)
      .map((g) => ({ groupId: g.groupId, name: groups[g.groupId].name.trim() || g.name, latitude: g.lat, longitude: g.lon }));
    const selectedGroups = new Set(sites.map((s) => s.groupId));
    const devices = preview.groups
      .filter((g) => selectedGroups.has(g.groupId))
      .flatMap((g) => (hostsByGroup[g.groupId] ?? [])
        .filter((h) => !h.alreadyImported && hosts[h.hostId]?.selected)
        .map((h) => ({
          hostId: h.hostId, groupId: g.groupId, name: h.name, ip: h.ip, category: hosts[h.hostId].category,
          sector: hosts[h.hostId].sector.trim() || null, snmpEnabled: h.snmpEnabled, snmpCommunity: h.snmpCommunity,
        })));
    return { sites, devices };
  }, [preview, groups, hosts, hostsByGroup]);

  async function doImport() {
    if (!request) return;
    setBusy(true);
    setError(null);
    try {
      setResult(await api.zabbix.import(request));
      setStep(3);
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  const setGroup = (id: string, patch: Partial<GroupSel>) => setGroups((g) => ({ ...g, [id]: { ...g[id], ...patch } }));
  const setHost = (id: string, patch: Partial<HostSel>) => setHosts((h) => ({ ...h, [id]: { ...h[id], ...patch } }));

  return (
    <div className="page">
      <PageHeader title="Importar do Zabbix" subtitle="Traga filiais (grupos de hosts) e equipamentos (hosts) do Zabbix 6.0. Nada é alterado no Zabbix." />
      <Stepper step={step} />

      {step === 1 && (
        <section className="panel narrow-panel">
          <Field label="URL do Zabbix" help="Endereço da interface web, ex.: http://zabbix.empresa.local/zabbix">
            <input value={url} onChange={(e) => setUrl(e.target.value)} placeholder="http://zabbix.empresa.local/zabbix" />
          </Field>
          <Field label="Token de API" help={<>No Zabbix 6.0: <b>Administração → Geral → Tokens de API</b>; use um usuário <b>somente leitura</b>.</>}>
            <input className="mono" type="password" value={token} onChange={(e) => setToken(e.target.value)} autoComplete="off" />
          </Field>
          {error && <div className="alert alert-down">{error}</div>}
          <div className="btn-row">
            <button className="btn btn-primary" onClick={loadPreview} disabled={busy}>
              {busy ? 'Conectando…' : <>Ver prévia <Icon name="chevronRight" size={16} /></>}
            </button>
          </div>
        </section>
      )}

      {step === 2 && preview && request && (
        <>
          <div className="import-summary">
            <span>Zabbix {preview.version}</span>
            <span><b>{request.sites.length}</b> filial(s)</span>
            <span><b>{request.devices.length}</b> equipamento(s) a importar</span>
          </div>
          {preview.groups.map((g) => {
            const sel = groups[g.groupId];
            const list = hostsByGroup[g.groupId] ?? [];
            return (
              <section key={g.groupId} className={`panel import-group${sel.selected ? '' : ' off'}`}>
                <div className="import-group-head">
                  <input type="checkbox" checked={sel.selected} onChange={(e) => setGroup(g.groupId, { selected: e.target.checked })} aria-label={`Importar ${g.name}`} />
                  <div className="import-group-name">
                    <small className="muted">Grupo "{g.name}" → filial</small>
                    <input value={sel.name} disabled={!sel.selected || !!g.existingSiteId} onChange={(e) => setGroup(g.groupId, { name: e.target.value })} />
                  </div>
                  {g.existingSiteId && <span className="tag tag-info">UNIDADE JÁ EXISTE</span>}
                  {g.lat == null && <span className="tag">SEM LOCALIZAÇÃO</span>}
                  <span className="muted small">{list.length} host(s)</span>
                </div>
                {list.length > 0 && (
                  <div className="table-wrap">
                    <table className="table compact">
                      <thead><tr><th /><th>Host</th><th>IP</th><th>Categoria</th><th>Setor</th><th>SNMP</th></tr></thead>
                      <tbody>
                        {list.map((h) => {
                          const hs = hosts[h.hostId];
                          const disabled = h.alreadyImported || !sel.selected;
                          return (
                            <tr key={h.hostId} className={disabled ? 'row-disabled' : ''}>
                              <td><input type="checkbox" checked={hs.selected && !h.alreadyImported} disabled={disabled} onChange={(e) => setHost(h.hostId, { selected: e.target.checked })} /></td>
                              <td>{h.name} {h.alreadyImported && <span className="tag">JÁ IMPORTADO</span>}</td>
                              <td className="mono">{h.ip}</td>
                              <td>
                                <select value={hs.category} disabled={disabled} onChange={(e) => setHost(h.hostId, { category: e.target.value as DeviceCategory })}>
                                  {CATEGORY_ORDER.map((c) => <option key={c} value={c}>{CATEGORY_LABELS[c]}</option>)}
                                </select>
                              </td>
                              <td><input value={hs.sector} disabled={disabled} placeholder="Setor" onChange={(e) => setHost(h.hostId, { sector: e.target.value })} /></td>
                              <td className="muted">{h.snmpEnabled ? 'Sim' : '—'}</td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>
                )}
              </section>
            );
          })}
          {error && <div className="alert alert-down">{error}</div>}
          <div className="sticky-actions">
            <button className="btn btn-secondary" onClick={() => setStep(1)}><Icon name="arrowLeft" size={16} /> Voltar</button>
            <button className="btn btn-primary" onClick={doImport} disabled={busy || (request.sites.length === 0 && request.devices.length === 0)}>
              {busy ? 'Importando…' : `Importar ${request.sites.length} filial(s) e ${request.devices.length} equipamento(s)`}
            </button>
          </div>
        </>
      )}

      {step === 3 && result && (
        <section className="panel narrow-panel center">
          <div className="success-icon"><Icon name="checkCircle" size={48} /></div>
          <h2>Importação concluída</h2>
          <p><b>{result.sitesCreated}</b> filial(s) e <b>{result.devicesCreated}</b> equipamento(s) criados.</p>
          {request && request.sites.some((s) => s.latitude == null) && (
            <div className="alert alert-warn">
              <Icon name="pin" size={16} /> Algumas filiais estão sem localização. Defina o endereço ou clique no mapa em <Link to="/cadastro/unidades">Filiais</Link> para que apareçam no painel.
            </div>
          )}
          <p className="muted small">Revise também quais equipamentos são os <b>links</b> de cada filial (principal e backup) e escolha a operadora de cada um.</p>
          <div className="btn-row center">
            <Link className="btn btn-primary" to="/cadastro/unidades">Ir para Filiais</Link>
            <Link className="btn btn-secondary" to="/cadastro/equipamentos">Ver equipamentos</Link>
          </div>
        </section>
      )}
    </div>
  );
}

function Stepper({ step }: { step: number }) {
  const steps = ['Conexão', 'Prévia e revisão', 'Concluído'];
  return (
    <ol className="stepper">
      {steps.map((s, i) => (
        <li key={s} className={i + 1 === step ? 'active' : i + 1 < step ? 'done' : ''}>
          <span className="stepper-num">{i + 1 < step ? <Icon name="check" size={14} /> : i + 1}</span> {s}
        </li>
      ))}
    </ol>
  );
}

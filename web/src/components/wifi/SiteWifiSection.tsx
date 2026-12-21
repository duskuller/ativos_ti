// Tela da filial → Wi-Fi: plantas (andares), mapa de calor, régua de horas, painel da antena e posicionamento.
import { useEffect, useMemo, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage } from '../../api';
import type { SiteWifi, WifiAp } from '../../api/types';
import { useAsync } from '../../lib/useAsync';
import { fmtClients, levelOf, planImagesFromFile, toneOf, WIFI_LEVEL_LABEL } from '../../lib/wifi';
import { Icon } from '../Icon';
import { ErrorBox, Loading } from '../ui';
import { WifiMap } from './WifiMap';
import '../../styles/wifi.css';

const NOW = -1;

export function SiteWifiSection({ siteId }: { siteId: string }) {
  const wifi = useAsync(() => api.wifi.site(siteId), [siteId]);
  const history = useAsync(() => api.wifi.history(siteId, 24), [siteId]);
  const [planId, setPlanId] = useState<string | null>(null);
  const [heat, setHeat] = useState(true);
  const [hourIdx, setHourIdx] = useState(NOW);
  const [selected, setSelected] = useState<string | null>(null);
  const [editing, setEditing] = useState(false);
  const [placing, setPlacing] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [msg, setMsg] = useState<{ tone: 'ok' | 'down'; text: string } | null>(null);
  const fileInput = useRef<HTMLInputElement>(null);
  const replaceInput = useRef<HTMLInputElement>(null);

  // Atualiza a cada minuto (a leitura do ExtremeCloud IQ é de 5 em 5 minutos).
  const { reload } = wifi;
  useEffect(() => {
    const t = window.setInterval(() => { if (!editing) void reload(); }, 60_000);
    return () => window.clearInterval(t);
  }, [reload, editing]);

  const data: SiteWifi | null = wifi.data;
  const plans = data?.plans ?? [];
  const plan = plans.find((p) => p.id === planId) ?? plans[0] ?? null;
  useEffect(() => { if (plan && plan.id !== planId) setPlanId(plan.id); }, [plan, planId]);

  const aps = data?.aps ?? [];
  const onPlan = plan ? aps.filter((a) => a.floorPlanId === plan.id && a.x != null) : [];
  const unplaced = aps.filter((a) => a.floorPlanId == null || a.x == null);
  const hours = history.data?.hours ?? [];
  const counts = useMemo(() => {
    if (hourIdx === NOW || !history.data) return undefined;
    const map: Record<string, number | null> = {};
    for (const a of aps) {
      const v = history.data.aps[a.deviceId]?.[hourIdx];
      map[a.deviceId] = v == null ? null : Math.round(v);
    }
    return map;
  }, [hourIdx, history.data, aps]);
  const valueOf = (a: WifiAp) => (counts ? counts[a.deviceId] ?? null : a.connected === false ? null : a.clients);
  const sel = onPlan.find((a) => a.deviceId === selected) ?? onPlan[0] ?? null;
  const floorTotal = onPlan.reduce((s, a) => s + (valueOf(a) ?? 0), 0);
  const fullCount = onPlan.filter((a) => toneOf(valueOf(a), counts ? { ...a, connected: null } : a) === 'down').length;
  const hourTotals = hours.map((_, i) => onPlan.reduce((s, a) => s + (history.data?.aps[a.deviceId]?.[i] ?? 0), 0));
  const peakIdx = hourTotals.length ? hourTotals.indexOf(Math.max(...hourTotals)) : -1;
  const hourLabel = (i: number) => (i === NOW ? 'agora' : `${new Date(hours[i]).getHours()}h`);

  async function run(action: () => Promise<unknown>, ok?: string) {
    setBusy(true); setMsg(null);
    try { await action(); if (ok) setMsg({ tone: 'ok', text: ok }); await wifi.reload(); }
    catch (e) { setMsg({ tone: 'down', text: errorMessage(e) }); }
    finally { setBusy(false); }
  }

  async function addPlans(file: File) {
    await run(async () => {
      const images = await planImagesFromFile(file);
      let last: string | null = null;
      for (const img of images) last = (await api.wifi.addPlan(siteId, img.blob, img.name)).id;
      if (last) setPlanId(last);
      setEditing(true);
    }, 'Planta enviada. Agora arraste as antenas para o lugar certo.');
  }

  async function place(id: string, x: number | null, y: number | null) {
    if (!plan) return;
    // Atualiza na tela na hora (o servidor confirma em seguida).
    wifi.setData?.((d) => d && { ...d, aps: d.aps.map((a) => (a.deviceId === id ? { ...a, floorPlanId: x == null ? null : plan.id, x, y } : a)) });
    setPlacing(null);
    try { await api.wifi.place(plan.id, [{ deviceId: id, x, y }]); setSelected(x == null ? null : id); }
    catch (e) { setMsg({ tone: 'down', text: errorMessage(e) }); await wifi.reload(); }
  }

  if (wifi.error) return <section className="panel"><h2 className="panel-title">Wi-Fi</h2><ErrorBox error={wifi.error} onRetry={wifi.reload} /></section>;
  if (!data) return <section className="panel"><h2 className="panel-title">Wi-Fi</h2><Loading /></section>;
  if (aps.length === 0 && plans.length === 0) return null; // filial sem antenas

  return (
    <section className="panel wifi-section" aria-labelledby="wifi-title">
      <div className="wifi-head">
        <h2 className="panel-title" id="wifi-title">Wi-Fi · mapa de calor
          {data.integration && <span className="muted"> · {fmtClients(data.clients)} agora</span>}</h2>
        <div className="wifi-head-actions">
          <input ref={fileInput} type="file" hidden accept="image/png,image/jpeg,image/webp,application/pdf"
            onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void addPlans(f); }} />
          <input ref={replaceInput} type="file" hidden accept="image/png,image/jpeg,image/webp,application/pdf"
            onChange={(e) => {
              const f = e.target.files?.[0]; e.target.value = '';
              if (f && plan) void run(async () => { const [img] = await planImagesFromFile(f); await api.wifi.replaceImage(plan.id, img.blob); }, 'Imagem da planta trocada.');
            }} />
          <button className="btn btn-secondary" disabled={busy} onClick={() => fileInput.current?.click()}><Icon name="upload" size={15} /> Adicionar planta</button>
        </div>
      </div>
      {!data.integration && (
        <div className="alert alert-info" role="status"><Icon name="info" size={16} />
          <span>Para ver quantos aparelhos estão em cada antena, ligue a leitura do ExtremeCloud IQ em <Link to="/configuracoes/antenas">Configurações → Antenas</Link>.</span></div>
      )}
      {msg && <div className={`alert alert-${msg.tone}`} role="status">{msg.text}</div>}

      {plans.length === 0 ? (
        <div className="wifi-empty">
          <Icon name="upload" size={22} />
          <div><b>Envie a planta da filial</b><p className="muted small">Imagem (PNG, JPG) ou PDF — cada página do PDF vira um andar. Depois é só arrastar as antenas para o lugar.</p></div>
          <button className="btn btn-primary" disabled={busy} onClick={() => fileInput.current?.click()}>{busy ? 'Enviando…' : 'Escolher arquivo'}</button>
        </div>
      ) : plan && (
        <div className="wifi-grid">
          <div className="wifi-main">
            <div className="wifi-tools">
              <div className="segmented" role="group" aria-label="Andar">
                {plans.map((p) => <button key={p.id} className={p.id === plan.id ? 'active' : ''} aria-pressed={p.id === plan.id} onClick={() => { setPlanId(p.id); setSelected(null); }}>{p.name}</button>)}
              </div>
              <div className="wifi-tools-right">
                <div className="segmented" role="group" aria-label="Exibição">
                  <button className={heat ? 'active' : ''} aria-pressed={heat} onClick={() => setHeat(true)}>Mapa de calor</button>
                  <button className={!heat ? 'active' : ''} aria-pressed={!heat} onClick={() => setHeat(false)}>Só antenas</button>
                </div>
                <button className={`btn ${editing ? 'btn-primary' : 'btn-secondary'}`} onClick={() => { setEditing(!editing); setPlacing(null); }}>
                  <Icon name={editing ? 'check' : 'edit'} size={15} /> {editing ? 'Concluir' : 'Posicionar antenas'}
                </button>
              </div>
            </div>

            <div className="wifi-stats">
              <div><b>{floorTotal}</b><span>aparelhos {hourIdx === NOW ? 'agora' : `às ${hourLabel(hourIdx)}`}</span></div>
              <div className={fullCount ? 'tone-text-down' : ''}><b>{fullCount}</b><span>{fullCount === 1 ? 'antena cheia' : 'antenas cheias'}</span></div>
              <div><b>{peakIdx >= 0 && hourTotals[peakIdx] > 0 ? hourLabel(peakIdx) : '—'}</b><span>pico nas últimas 24 h</span></div>
            </div>

            {editing && (
              <div className="alert alert-info" role="status"><Icon name="info" size={16} />
                <span>{placing ? <>Clique na planta onde fica <b>{aps.find((a) => a.deviceId === placing)?.name}</b>.</> : 'Arraste as antenas para o lugar certo. Antenas fora da planta ficam na lista ao lado.'}</span></div>
            )}

            <WifiMap plan={plan} aps={aps} counts={counts} heat={heat} selected={sel?.deviceId} onSelect={setSelected}
              editable={editing} placing={placing} onPlace={(id, x, y) => void place(id, x, y)} />

            {hours.length > 0 && (
              <div className="wifi-time">
                <label htmlFor="wifi-hour" className="small muted">Horário</label>
                <input id="wifi-hour" type="range" min={0} max={hours.length} value={hourIdx === NOW ? hours.length : hourIdx}
                  onChange={(e) => { const v = Number(e.target.value); setHourIdx(v >= hours.length ? NOW : v); }}
                  aria-valuetext={hourLabel(hourIdx)} />
                <output htmlFor="wifi-hour">{hourIdx === NOW ? 'Agora' : `${hourLabel(hourIdx)} (média da hora)`}</output>
              </div>
            )}
            <div className="wifi-legend small muted" aria-hidden="true">
              <span><i className="ok" /> tranquila</span><span><i className="warn" /> movimentada</span><span><i className="down" /> cheia</span><span><i className="off" /> sem leitura</span>
            </div>
            {editing && (
              <div className="wifi-plan-admin">
                <PlanName key={plan.id} name={plan.name} onSave={(n) => run(() => api.wifi.updatePlan(plan.id, { name: n }), 'Nome salvo.')} />
                <button className="btn btn-secondary" disabled={busy} onClick={() => replaceInput.current?.click()}>Trocar imagem</button>
                <button className="btn btn-danger-ghost" disabled={busy} onClick={() => {
                  if (window.confirm(`Excluir a planta "${plan.name}"? As antenas saem da planta (nada mais é apagado).`))
                    void run(() => api.wifi.deletePlan(plan.id), 'Planta excluída.');
                }}>Excluir planta</button>
              </div>
            )}
          </div>

          <aside className="wifi-side">
            {sel && !editing && <ApPanel ap={sel} value={valueOf(sel)} hourLabel={hourIdx === NOW ? 'agora' : `às ${hourLabel(hourIdx)}`}
              series={history.data?.aps[sel.deviceId] ?? []} hours={hours} onSaved={() => void wifi.reload()} />}
            {editing && (
              <>
                <h3 className="wifi-side-title">Fora da planta</h3>
                {unplaced.length === 0 ? <p className="muted small">Todas as antenas da filial já estão em alguma planta.</p> : (
                  <ul className="wifi-ap-list">
                    {unplaced.map((a) => (
                      <li key={a.deviceId}>
                        <button className="wifi-ap-btn" aria-pressed={placing === a.deviceId} onClick={() => setPlacing(placing === a.deviceId ? null : a.deviceId)}>
                          <i className={`dot ${toneOf(a.clients, a)}`} /><span><b>{a.name}</b><br /><span className="small muted mono">{a.ip}</span></span>
                          <span className="small">{placing === a.deviceId ? 'clique na planta' : 'colocar'}</span>
                        </button>
                      </li>
                    ))}
                  </ul>
                )}
                <p className="muted small">Só aparecem equipamentos do tipo <b>Antena / Access Point</b> desta filial (ou já lidos no ExtremeCloud IQ).</p>
              </>
            )}
            <h3 className="wifi-side-title">Antenas {editing ? 'nesta planta' : `· ${plan.name}`}</h3>
            {onPlan.length === 0 ? <p className="muted small">Nenhuma antena nesta planta. Clique em <b>Posicionar antenas</b>.</p> : (
              <ul className="wifi-ap-list">
                {[...onPlan].sort((x, y) => (valueOf(y) ?? -1) - (valueOf(x) ?? -1)).map((a) => {
                  const n = valueOf(a);
                  return (
                    <li key={a.deviceId}>
                      <button className="wifi-ap-btn" aria-pressed={sel?.deviceId === a.deviceId} onClick={() => setSelected(a.deviceId)}>
                        <i className={`dot ${toneOf(n, counts ? { ...a, connected: null } : a)}`} /><span><b>{a.name}</b></span><b className="n">{n ?? '×'}</b>
                      </button>
                      {editing && <button className="btn-link small" onClick={() => void place(a.deviceId, null, null)}>tirar da planta</button>}
                    </li>
                  );
                })}
              </ul>
            )}
          </aside>
        </div>
      )}
    </section>
  );
}

function PlanName({ name, onSave }: { name: string; onSave: (n: string) => void }) {
  const [v, setV] = useState(name);
  return (
    <form className="input-row" onSubmit={(e) => { e.preventDefault(); if (v.trim() && v.trim() !== name) onSave(v.trim()); }}>
      <input value={v} onChange={(e) => setV(e.target.value)} maxLength={60} aria-label="Nome da planta" />
      <button className="btn btn-secondary" disabled={!v.trim() || v.trim() === name}>Renomear</button>
    </form>
  );
}

function ApPanel({ ap, value, hourLabel, series, hours, onSaved }: {
  ap: WifiAp; value: number | null; hourLabel: string; series: (number | null)[]; hours: string[]; onSaved: () => void;
}) {
  const [limits, setLimits] = useState({ warn: String(ap.warnAbove), full: String(ap.fullAbove) });
  const [err, setErr] = useState<string | null>(null);
  const [edit, setEdit] = useState(false);
  useEffect(() => { setLimits({ warn: String(ap.warnAbove), full: String(ap.fullAbove) }); setEdit(false); setErr(null); }, [ap.deviceId, ap.warnAbove, ap.fullAbove]);
  const tone = toneOf(value, ap);
  const vals = series.map((v) => v ?? 0);
  const max = Math.max(1, ...vals);
  const peak = vals.length ? vals.indexOf(Math.max(...vals)) : -1;

  async function save(warn: number | null, full: number | null) {
    setErr(null);
    try { await api.wifi.limits(ap.deviceId, warn, full); setEdit(false); onSaved(); }
    catch (e) { setErr(errorMessage(e)); }
  }

  return (
    <div className="wifi-det">
      <div className="wifi-det-head">
        <h3>{ap.name}</h3>
        <span className={`tag tag-${tone === 'off' ? 'unknown' : tone}`}>
          {ap.connected === false ? 'desconectada' : value == null ? 'sem leitura' : WIFI_LEVEL_LABEL[levelOf(value, ap)]}</span>
      </div>
      <div className="wifi-det-big">{value ?? '—'} <small className="muted">aparelhos {hourLabel}</small></div>
      <dl className="wifi-kv">
        <dt>IP</dt><dd className="mono">{ap.ip}</dd>
        <dt>Pico (24 h)</dt><dd>{peak >= 0 && vals[peak] > 0 ? `${new Date(hours[peak]).getHours()}h · ${Math.round(vals[peak])}` : '—'}</dd>
        <dt>Laranja acima de</dt><dd>{ap.warnAbove}</dd>
        <dt>Cheia acima de</dt><dd>{ap.fullAbove} {!edit && <button className="btn-link small" onClick={() => setEdit(true)}>editar</button>}</dd>
      </dl>
      {edit && (
        <form className="wifi-limits" onSubmit={(e) => { e.preventDefault(); void save(Number(limits.warn), Number(limits.full)); }}>
          <label>Laranja acima de <input type="number" min={1} max={1000} value={limits.warn} onChange={(e) => setLimits({ ...limits, warn: e.target.value })} /></label>
          <label>Cheia acima de <input type="number" min={2} max={1000} value={limits.full} onChange={(e) => setLimits({ ...limits, full: e.target.value })} /></label>
          <div className="input-row">
            <button className="btn btn-primary">Salvar</button>
            {ap.customLimits && <button type="button" className="btn btn-secondary" onClick={() => void save(null, null)}>Voltar ao padrão (20/40)</button>}
          </div>
          {err && <div className="field-error">{err}</div>}
        </form>
      )}
      {vals.length > 0 && (
        <>
          <div className="wifi-mini" role="img" aria-label="Aparelhos nas últimas 24 horas">
            {vals.map((v, i) => <span key={i} style={{ height: `${Math.max(4, (v / max) * 100)}%` }} title={`${new Date(hours[i]).getHours()}h: ${Math.round(v)}`} />)}
          </div>
          <div className="wifi-mini-axis small muted"><span>{new Date(hours[0]).getHours()}h</span><span>agora</span></div>
        </>
      )}
    </div>
  );
}

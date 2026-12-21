// TV → visão "Wi-Fi": mapa de calor de cada andar com antenas posicionadas, trocando sozinho a cada 20 s.
import { useEffect, useMemo, useRef, useState } from 'react';
import { api, errorMessage } from '../../api';
import type { SiteWifi } from '../../api/types';
import { toneOf } from '../../lib/wifi';
import { WifiMap } from './WifiMap';
import '../../styles/wifi.css';

const ROTATE_MS = 20_000;
const REFRESH_MS = 30_000;

export function WifiTvView({ refreshKey }: { refreshKey: string }) {
  const [data, setData] = useState<SiteWifi[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [idx, setIdx] = useState(0);
  const last = useRef(0);

  // Recarrega quando o painel muda (no máximo a cada 30 s) e a cada 30 s.
  useEffect(() => {
    if (Date.now() - last.current < REFRESH_MS && data) return;
    last.current = Date.now();
    api.wifi.overview().then((d) => { setData(d); setError(null); }).catch((e) => setError(errorMessage(e)));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [refreshKey]);
  useEffect(() => {
    const t = window.setInterval(() => {
      last.current = Date.now();
      api.wifi.overview().then((d) => { setData(d); setError(null); }).catch((e) => setError(errorMessage(e)));
    }, REFRESH_MS);
    return () => window.clearInterval(t);
  }, []);

  const slides = useMemo(() => (data ?? []).flatMap((s) => s.plans
    .filter((p) => s.aps.some((a) => a.floorPlanId === p.id && a.x != null))
    .map((p) => ({ site: s, plan: p }))), [data]);
  useEffect(() => {
    if (slides.length < 2) return;
    const t = window.setInterval(() => setIdx((i) => (i + 1) % slides.length), ROTATE_MS);
    return () => window.clearInterval(t);
  }, [slides.length]);

  if (error && !data) return <div className="allgood empty"><div><h2>Não foi possível carregar o Wi-Fi</h2><p>{error}</p></div></div>;
  if (!data) return <div className="allgood empty"><div><h2>Carregando o Wi-Fi…</h2></div></div>;
  if (slides.length === 0) return <div className="allgood empty"><div><h2>Nenhuma planta com antenas</h2><p>Envie a planta na tela da filial e posicione as antenas.</p></div></div>;

  const cur = slides[idx % slides.length];
  const next = slides[(idx + 1) % slides.length];
  const aps = cur.site.aps.filter((a) => a.floorPlanId === cur.plan.id && a.x != null);
  const list = [...aps].sort((x, y) => (y.connected === false ? -1 : y.clients ?? -1) - (x.connected === false ? -1 : x.clients ?? -1));
  const total = aps.reduce((s, a) => s + (a.connected === false ? 0 : a.clients ?? 0), 0);
  const full = list.filter((a) => toneOf(a.clients, a) === 'down');
  const off = list.filter((a) => a.connected === false);
  const many = cur.site.plans.length > 1;

  return (
    <main className="wifi-tv" aria-live="polite">
      <div className="wifi-tv-head">
        <div>
          <div className="k">Wi-Fi · mapa de calor</div>
          <h2>{cur.site.siteName}{many ? ` · ${cur.plan.name}` : ''}</h2>
        </div>
      </div>
      <div className="wifi-tv-body">
        <div className="wifi-tv-planbox"><WifiMap key={cur.plan.id} plan={cur.plan} aps={cur.site.aps} tv /></div>
        <div className="wifi-tv-side">
          <div className="wifi-tv-total"><b>{total}</b><span>{total === 1 ? 'aparelho conectado agora' : 'aparelhos conectados agora'}</span></div>
          {full.length > 0 ? (
            <div className="wifi-tv-alert">{full.map((a) => a.name).join(', ')} {full.length > 1 ? 'cheias' : 'cheia'} · {full.map((a) => a.clients).join(', ')} aparelhos</div>
          ) : off.length > 0 ? (
            <div className="wifi-tv-alert off">{off.map((a) => a.name).join(', ')} {off.length > 1 ? 'desconectadas' : 'desconectada'}</div>
          ) : null}
          {list.slice(0, full.length || off.length ? 4 : 5).map((a) => {
            const t = toneOf(a.clients, a);
            return <div key={a.deviceId} className={`wifi-tv-ap ${t}`}><i /><span>{a.name}</span><b>{a.connected === false || a.clients == null ? '×' : a.clients}</b></div>;
          })}
        </div>
      </div>
      <div className="wifi-tv-foot">
        <div className="wifi-tv-leg">
          <span style={{ ['--c' as string]: 'var(--ok)' }}>até {aps[0]?.warnAbove ?? 20}</span>
          <span style={{ ['--c' as string]: 'var(--warn)' }}>{(aps[0]?.warnAbove ?? 20) + 1} a {aps[0]?.fullAbove ?? 40}</span>
          <span style={{ ['--c' as string]: 'var(--down)' }}>cheia ({(aps[0]?.fullAbove ?? 40)}+)</span>
        </div>
        {slides.length > 1 && (
          <div className="wifi-tv-dots" aria-label={`Tela ${idx % slides.length + 1} de ${slides.length}`}>
            {slides.map((s, i) => <i key={s.plan.id} className={i === idx % slides.length ? 'on' : ''} />)}
            <span style={{ marginLeft: '0.5rem' }}>próxima: {next.site.siteName}{next.site.plans.length > 1 ? ` · ${next.plan.name}` : ''}</span>
          </div>
        )}
      </div>
    </main>
  );
}

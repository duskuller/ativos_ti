// Velocidade do link: barras de uso agora (download/upload × contratado) e gráfico das últimas 24 h.
import { useEffect, useRef, useState } from 'react';
import { api, type TrafficDto } from '../api';
import { formatMbps, trafficTone } from '../lib/traffic';
import { Icon } from './Icon';

const W = 600, H = 130;

function percent(v: number | null, bw: number | null) {
  return v != null && bw ? Math.round((v * 100) / bw) : null;
}

function UsageBar({ label, value, bw }: { label: string; value: number | null; bw: number | null }) {
  const p = percent(value, bw);
  const tone = trafficTone(p);
  return (
    <div className="usage-row">
      <span className="usage-label">{label}</span>
      <div className="usage-track" role="img" aria-label={`${label}: ${value == null ? 'sem medição' : formatMbps(value)}${p != null ? `, ${p}% do contratado` : ''}`}>
        <div className={`usage-fill tone-${tone}`} style={{ width: `${Math.min(100, p ?? 0)}%` }} />
      </div>
      <span className="usage-value">
        {value == null ? '—' : formatMbps(value)}{p != null && <b className={`usage-pct tone-${tone}`}> · {p}%</b>}
      </span>
    </div>
  );
}

export function LinkTrafficChart({ deviceId }: { deviceId: string }) {
  const [data, setData] = useState<TrafficDto | null>(null);
  const [error, setError] = useState(false);
  const [hover, setHover] = useState<number | null>(null);
  const svgRef = useRef<SVGSVGElement>(null);

  useEffect(() => {
    let alive = true;
    const load = () => api.traffic.get(deviceId).then((d) => { if (alive) { setData(d); setError(false); } }).catch(() => { if (alive) setError(true); });
    void load();
    const t = window.setInterval(load, 60_000);
    return () => { alive = false; window.clearInterval(t); };
  }, [deviceId]);

  if (error && !data) return <div className="muted small">Não foi possível carregar o tráfego.</div>;
  if (!data) return null;
  const bw = data.bandwidthMbps;
  const pts = data.points;
  const now = Date.now();
  const from = now - 24 * 3600_000;
  const max = Math.max(bw ?? 0, ...pts.map((p) => Math.max(p.inMaxMbps, p.inMbps, p.outMbps)), 1) * 1.08;
  const x = (iso: string) => ((new Date(iso).getTime() - from) / (now - from)) * W;
  const y = (v: number) => H - (v / max) * H;
  const line = (k: 'inMbps' | 'outMbps') => pts.map((p, i) => `${i ? 'L' : 'M'}${x(p.at).toFixed(1)},${y(p[k]).toFixed(1)}`).join('');
  const area = pts.length ? `${line('inMbps')}L${x(pts[pts.length - 1].at).toFixed(1)},${H}L${x(pts[0].at).toFixed(1)},${H}Z` : '';
  const hp = hover != null ? pts[hover] : null;

  function onMove(e: React.PointerEvent<SVGSVGElement>) {
    if (!pts.length || !svgRef.current) return;
    const r = svgRef.current.getBoundingClientRect();
    const fx = ((e.clientX - r.left) / r.width) * W;
    let best = 0;
    pts.forEach((p, i) => { if (Math.abs(x(p.at) - fx) < Math.abs(x(pts[best].at) - fx)) best = i; });
    setHover(best);
  }

  const peak = pts.reduce<null | (typeof pts)[number]>((a, p) => (!a || p.inMaxMbps > a.inMaxMbps ? p : a), null);
  const time = (iso: string) => new Date(iso).toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' });

  return (
    <div className="traffic-box">
      <UsageBar label="Download" value={data.inMbps} bw={bw} />
      <UsageBar label="Upload" value={data.outMbps} bw={bw} />
      {data.full && (
        <div className="traffic-full"><Icon name="alert" size={14} /> Link quase cheio: acima de 90% do contratado há mais de 10 minutos.</div>
      )}
      {data.inMbps == null && (
        <div className="muted small">Sem medição recente{data.at ? ` (última às ${time(data.at)})` : ''}. Confira o SNMP do equipamento e a porta cadastrada.</div>
      )}
      {pts.length > 1 && (
        <div className="traffic-chart">
          <div className="traffic-legend">
            <span><i className="sw sw-1" /> Download</span>
            <span><i className="sw sw-2" /> Upload</span>
            {bw && <span><i className="sw sw-ref" /> Contratado ({formatMbps(bw)})</span>}
            {peak && <span className="muted">Pico: {formatMbps(peak.inMaxMbps)} às {time(peak.at)}</span>}
          </div>
          <div className="traffic-plot">
            <svg ref={svgRef} viewBox={`0 0 ${W} ${H}`} preserveAspectRatio="none" onPointerMove={onMove} onPointerLeave={() => setHover(null)}
              role="img" aria-label="Tráfego das últimas 24 horas">
              {[0.25, 0.5, 0.75].map((f) => <line key={f} x1={0} x2={W} y1={H * f} y2={H * f} className="grid" />)}
              <path d={area} className="area-1" />
              <path d={line('inMbps')} className="line-1" />
              <path d={line('outMbps')} className="line-2" />
              {bw && <line x1={0} x2={W} y1={y(bw)} y2={y(bw)} className="ref" />}
              {hp && <line x1={x(hp.at)} x2={x(hp.at)} y1={0} y2={H} className="cross" />}
            </svg>
            {hp && (
              <div className="traffic-tip" style={{ left: `${Math.min(80, Math.max(0, (x(hp.at) / W) * 100 - 10))}%` }}>
                <b>{time(hp.at)}</b><br />
                <i className="sw sw-1" /> {formatMbps(hp.inMbps)}{bw ? ` (${percent(hp.inMbps, bw)}%)` : ''}<br />
                <i className="sw sw-2" /> {formatMbps(hp.outMbps)}
              </div>
            )}
          </div>
          <div className="traffic-axis"><span>há 24 h</span><span>há 12 h</span><span>agora</span></div>
        </div>
      )}
    </div>
  );
}

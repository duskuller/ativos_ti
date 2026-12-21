// Planta com as antenas e o mapa de calor (tela da filial e TV). x/y das antenas: 0 a 1 da largura/altura da planta.
import { useEffect, useRef, useState, type PointerEvent as RPointerEvent } from 'react';
import { api } from '../../api';
import type { FloorPlan, WifiAp } from '../../api/types';
import { drawHeat, toneOf, type WifiTone } from '../../lib/wifi';

interface Props {
  plan: FloorPlan;
  aps: WifiAp[];
  /** Aparelhos a mostrar por antena (hora escolhida na régua); ausente = leitura de agora. */
  counts?: Record<string, number | null>;
  heat?: boolean;
  selected?: string | null;
  onSelect?: (id: string) => void;
  /** Modo de posicionar: arrastar antenas e clicar na planta para colocar a antena escolhida. */
  editable?: boolean;
  onPlace?: (id: string, x: number, y: number) => void;
  /** Antena escolhida na lista para colocar com um clique na planta. */
  placing?: string | null;
  tv?: boolean;
}

const COLOR: Record<WifiTone, string> = { ok: 'var(--ok)', warn: 'var(--warn)', down: 'var(--down)', off: 'var(--unknown)' };

export function WifiMap({ plan, aps, counts, heat = true, selected, onSelect, editable, onPlace, placing, tv }: Props) {
  const aspect = plan.width / Math.max(1, plan.height);
  const VW = 1000;
  const VH = Math.round(VW / aspect);
  const canvas = useRef<HTMLCanvasElement>(null);
  const svg = useRef<SVGSVGElement>(null);
  const [drag, setDrag] = useState<{ id: string; x: number; y: number } | null>(null);
  const placed = aps.filter((a) => a.floorPlanId === plan.id && a.x != null && a.y != null);
  const value = (a: WifiAp) => (counts ? counts[a.deviceId] ?? null : a.connected === false ? null : a.clients);
  const pos = (a: WifiAp) => (drag?.id === a.deviceId ? { x: drag.x, y: drag.y } : { x: a.x!, y: a.y! });

  const heatKey = placed.map((a) => `${a.deviceId}:${pos(a).x}:${pos(a).y}:${value(a)}`).join('|');
  useEffect(() => {
    const c = canvas.current;
    if (!c) return;
    if (!heat) { c.getContext('2d')?.clearRect(0, 0, c.width, c.height); return; }
    drawHeat(c, placed.map((a) => ({ ...pos(a), clients: value(a) ?? 0, fullAbove: a.fullAbove })), aspect, tv ? 1.1 : 1);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [heatKey, heat, aspect, tv]);

  function toFraction(e: { clientX: number; clientY: number }) {
    const r = svg.current!.getBoundingClientRect();
    return { x: Math.min(1, Math.max(0, (e.clientX - r.left) / r.width)), y: Math.min(1, Math.max(0, (e.clientY - r.top) / r.height)) };
  }

  function down(e: RPointerEvent<SVGGElement>, a: WifiAp) {
    onSelect?.(a.deviceId);
    if (!editable) return;
    e.preventDefault();
    (e.target as Element).setPointerCapture?.(e.pointerId);
    setDrag({ id: a.deviceId, ...pos(a) });
  }
  function move(e: RPointerEvent<SVGSVGElement>) {
    if (!drag) return;
    setDrag({ id: drag.id, ...toFraction(e) });
  }
  function up() {
    if (!drag) return;
    onPlace?.(drag.id, Math.round(drag.x * 10000) / 10000, Math.round(drag.y * 10000) / 10000);
    setDrag(null);
  }
  function clickPlan(e: React.MouseEvent<SVGSVGElement>) {
    if (!editable || !placing || drag) return;
    if ((e.target as Element).closest('.wifi-ap')) return;
    const f = toFraction(e);
    onPlace?.(placing, Math.round(f.x * 10000) / 10000, Math.round(f.y * 10000) / 10000);
  }

  const R = tv ? 34 : 25;
  const FS = tv ? 26 : 19;
  const LF = tv ? 18 : 14;
  return (
    <div className={`wifi-plan${tv ? ' tv' : ''}${editable ? ' editing' : ''}${placing ? ' placing' : ''}`} style={{ aspectRatio: `${plan.width} / ${plan.height}` }}>
      <img src={api.wifi.planImage(plan)} alt={`Planta ${plan.name}`} draggable={false} />
      <canvas ref={canvas} aria-hidden="true" />
      <svg ref={svg} viewBox={`0 0 ${VW} ${VH}`} onPointerMove={move} onPointerUp={up} onPointerCancel={() => setDrag(null)} onClick={clickPlan}
        role="group" aria-label={`Antenas em ${plan.name}`}>
        {placed.map((a) => {
          const n = value(a);
          const t = toneOf(n, counts ? { ...a, connected: null } : a);
          const { x, y } = pos(a);
          const cx = x * VW, cy = y * VH;
          const sel = selected === a.deviceId && !tv;
          const label = a.name.length > 18 ? `${a.name.slice(0, 17)}…` : a.name;
          const lw = Math.max(90, label.length * LF * 0.62 + 24);
          return (
            <g key={a.deviceId} className="wifi-ap" tabIndex={tv ? -1 : 0} role={tv ? undefined : 'button'}
              aria-label={`${a.name}: ${n == null ? 'sem leitura' : `${n} aparelhos`}`}
              onPointerDown={(e) => down(e, a)}
              onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); onSelect?.(a.deviceId); } }}>
              {tv && t === 'down' && <circle className="wifi-pulse" cx={cx} cy={cy} r={R + 10} style={{ fill: 'none', stroke: COLOR.down, strokeWidth: 5 }} />}
              {sel && <circle cx={cx} cy={cy} r={R + 9} style={{ fill: 'none', stroke: 'var(--accent)', strokeWidth: 4 }} />}
              <circle cx={cx} cy={cy} r={R} style={{ fill: COLOR[t], stroke: '#fff', strokeWidth: 4 }} />
              <text x={cx} y={cy + FS * 0.36} textAnchor="middle" fontSize={n == null ? FS + 3 : FS} fontWeight={800} style={{ fill: '#fff' }}>{n == null ? '×' : n}</text>
              <rect x={cx - lw / 2} y={cy + R + 8} width={lw} height={LF + 11} rx={(LF + 11) / 2} className="wifi-ap-pill" />
              <text x={cx} y={cy + R + 8 + LF + 3} textAnchor="middle" fontSize={LF} fontWeight={700} className="wifi-ap-label">{label}</text>
            </g>
          );
        })}
      </svg>
    </div>
  );
}

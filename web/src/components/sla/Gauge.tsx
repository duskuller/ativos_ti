// Velocímetro do SLA (Resumo): semicírculo com ponteiro, faixas vermelho/laranja/verde em relação à meta e marca ▲ da meta.
// Sem valor (null) = sem ponteiro, "—" e "Sem dados" em cinza: nunca um verde enganoso.
import type { ReactNode } from 'react';
import { GAUGE_END, GAUGE_START, GOAL_LABELS, arcPath, fmtPct, gaugeAngle, goalZone, polar } from '../../lib/sla';
import '../../styles/sla-dials.css';

const CX = 100, CY = 108, R = 78;
const PILL = { ok: 'p-ok', warn: 'p-warn', bad: 'p-down' } as const;

export function Gauge({ label, value, target, scaleMin, digits = 1, children }: {
  label: string;
  value: number | null | undefined;
  /** Meta (%): o verde começa nela. */
  target: number;
  /** Início da escala (50 no % no prazo, 95 na disponibilidade); valores abaixo ficam no começo. */
  scaleMin: number;
  /** Casas decimais do valor (1 no % no prazo, 2 na disponibilidade). */
  digits?: number;
  children?: ReactNode;
}) {
  const zone = goalZone(value, target, scaleMin);
  const has = zone != null && value != null;
  const aTarget = gaugeAngle(target, scaleMin);
  const aWarn = gaugeAngle(Math.max(scaleMin, target - 10), scaleMin);
  const aValue = has ? gaugeAngle(value, scaleMin) : GAUGE_START;
  const [mx, my] = polar(CX, CY, R + 10, aTarget);
  const ticks = [scaleMin, (scaleMin + 100) / 2, 100];
  const status = GOAL_LABELS[zone ?? 'none'];
  return (
    <div className={`sla-gauge z-${zone ?? 'none'}`}>
      <div className="sla-gauge-l">{label}</div>
      <svg viewBox="0 0 200 166" role="img"
        aria-label={`${label}: ${has ? fmtPct(value, digits) : 'sem dados'}, meta ${fmtPct(target, digits)}${has ? `, ${status.toLowerCase()}` : ''}`}>
        {has ? (
          <>
            {aWarn > GAUGE_START && <path className="zone zone-bad" d={arcPath(CX, CY, R, GAUGE_START, aWarn)} />}
            {aTarget > aWarn && <path className="zone zone-warn" d={arcPath(CX, CY, R, aWarn, aTarget)} />}
            {aTarget < GAUGE_END && <path className="zone zone-ok" d={arcPath(CX, CY, R, aTarget, GAUGE_END)} />}
            {aValue > GAUGE_START + 0.5 && <path className="progress" d={arcPath(CX, CY, R, GAUGE_START, aValue)} />}
          </>
        ) : (
          <path className="zone zone-none" d={arcPath(CX, CY, R, GAUGE_START, GAUGE_END)} />
        )}
        <path className="mark" d={`M${mx} ${my} l-5 -9 l10 0 z`} transform={`rotate(${aTarget} ${mx} ${my})`}>
          <title>{`Meta: ${fmtPct(target, digits)}`}</title>
        </path>
        {ticks.map((t) => {
          const [tx, ty] = polar(CX, CY, R + 20, gaugeAngle(t, scaleMin));
          return <text key={t} className="tick" x={tx} y={ty + 4} textAnchor="middle">{fmtPct(t, 1)}</text>;
        })}
        {has && (
          <g className="sla-gauge-needle" style={{ transform: `rotate(${aValue}deg)` }}>
            <line x1={CX} y1={CY} x2={CX} y2={CY - 62} />
          </g>
        )}
        <circle className="hub" cx={CX} cy={CY} r={8} />
        <circle className="hub-in" cx={CX} cy={CY} r={3} />
      </svg>
      {/* Valor fora do desenho: o ponteiro perto das pontas não passa por cima do número. */}
      <div className="sla-gauge-v" aria-hidden>{has ? fmtPct(value, digits) : '—'}</div>
      <span className={`sla-pill ${zone ? PILL[zone] : 'p-none'}`}>{status}</span>
      {children && <div className="sla-gauge-d">{children}</div>}
    </div>
  );
}

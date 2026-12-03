// Relógio do prazo de um incidente aberto: uma volta = o prazo do incidente. O ponteiro sai do 12 e o anel enche com a
// parte consumida (verde < 75%, laranja até vencer). Vencido: mostrador vermelho e um anel interno com o tempo além do
// prazo (no máximo mais uma volta).
import { arcPath, clockZone, fmtUsed, polar } from '../../lib/sla';
import '../../styles/sla-dials.css';

const C = 50, R = 40;
const TICKS = Array.from({ length: 12 }, (_, i) => i);

export function DeadlineClock({ used, size, className }: {
  /** Fração do prazo consumida (1 = venceu); null = prazo desconhecido. */
  used: number | null;
  /** Lado em px; sem ele o tamanho vem do CSS. */
  size?: number;
  className?: string;
}) {
  const zone = used == null ? 'none' : clockZone(used);
  const first = used == null ? 0 : Math.min(used, 1);
  const extra = used == null ? 0 : Math.max(0, Math.min(used - 1, 1));
  // Ponteiro: primeira volta = consumido; depois anda de novo pelo tempo além do prazo (para no 12 após a 2ª volta).
  const hand = used == null ? null : (used < 1 ? first : extra >= 1 ? 1 : extra) * 360;
  const [hx, hy] = polar(C, C, R - 12, hand ?? 0);
  return (
    <svg viewBox="0 0 100 100" width={size} height={size} className={`sla-clock z-${zone}${className ? ` ${className}` : ''}`}
      role="img" aria-label={used == null ? 'prazo desconhecido' : fmtUsed(used)}>
      <circle className="face" cx={C} cy={C} r={R + 4} />
      <circle className="track" cx={C} cy={C} r={R} />
      {first >= 1 ? <circle className="ring" cx={C} cy={C} r={R} />
        : first > 0 ? <path className="ring" d={arcPath(C, C, R, 0, first * 360)} /> : null}
      {extra > 0 && (extra >= 1
        ? <circle className="over" cx={C} cy={C} r={R - 11} />
        : <path className="over" d={arcPath(C, C, R - 11, 0, Math.max(4, extra * 360))} />)}
      {TICKS.map((i) => {
        const [x0, y0] = polar(C, C, R - 5, i * 30);
        const [x1, y1] = polar(C, C, R - (i % 3 ? 8 : 11), i * 30);
        return <line key={i} className={`tick${i % 3 ? '' : ' major'}`} x1={x0} y1={y0} x2={x1} y2={y1} />;
      })}
      {hand != null && <line className="hand" x1={C} y1={C} x2={hx} y2={hy} />}
      <circle className="hub" cx={C} cy={C} r={4.5} />
    </svg>
  );
}

// Quadro "SLA · prazos" do painel/TV: incidentes abertos com o tempo até o vencimento (só quando ligado em Configurações → SLA).
import type { SlaIncidentRow } from '../../api/types';
import { LEVEL_CLASS, LEVEL_LABELS, dueText } from '../../lib/sla';

export function SlaBox({ items, total, lateTotal, now }: {
  items: SlaIncidentRow[] | null | undefined;
  /** Total de abertos e de vencidos (a lista vem limitada a 5); sem eles, conta só a lista. */
  total?: number | null;
  lateTotal?: number | null;
  now: number;
}) {
  // Desligado (null) ou sem incidente aberto: o quadro não aparece.
  if (!items || items.length === 0) return null;
  const rows = items.map((i) => {
    const due = dueText(i.dueAt, now);
    const late = i.outcome === 'OpenLate' || due.late;
    const total = i.countedMinutes + (i.remainingMinutes ?? 0);
    const pct = late ? 100 : total > 0 ? Math.min(100, (i.countedMinutes / total) * 100) : 0;
    return { i, due, late, pct, tone: late ? 'down' : pct >= 75 ? 'warn' : 'ok' };
  });
  const openCount = Math.max(total ?? 0, items.length);
  const lateCount = Math.max(lateTotal ?? 0, rows.filter((r) => r.late).length);
  return (
    <>
      <h2 className="section-h">
        SLA · prazos <span className="count">{openCount}</span>
        {lateCount > 0 && <span className="count-bad">· {lateCount} {lateCount === 1 ? 'vencido' : 'vencidos'}</span>}
      </h2>
      <section className={`sla-tv${lateCount > 0 ? ' late' : ''}`} aria-label="Prazos de SLA dos incidentes abertos">
        {rows.map(({ i, due, pct, tone }) => (
          <div key={i.id} className="sla-tv-row">
            <div className="sla-tv-line">
              <span className={`sev ${LEVEL_CLASS[i.level]}`}>{LEVEL_LABELS[i.level].toUpperCase()}</span>
              <span className="sla-tv-what" title={`${i.siteName} · ${i.deviceName}`}>
                <b>{i.siteName.replace(/^Filial\s+/i, '')}</b> · {i.deviceName}
              </span>
              <span className={`sla-tv-due ${tone}`}>{due.text.replace(/^vence em /, 'faltam ')}</span>
            </div>
            <div className="sla-tv-bar"><i className={tone} style={{ width: `${pct}%` }} /></div>
          </div>
        ))}
      </section>
    </>
  );
}

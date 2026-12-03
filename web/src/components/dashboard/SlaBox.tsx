// Quadro "SLA · prazos" do painel/TV: incidentes abertos com o relógio do prazo e o tempo até o vencimento
// (só quando ligado em Configurações → SLA).
import type { SlaIncidentRow } from '../../api/types';
import { LEVEL_CLASS, LEVEL_LABELS, clockZone, deadlineUsed, dueText, fmtUsed } from '../../lib/sla';
import { DeadlineClock } from '../sla/DeadlineClock';

const ZONE_TONE = { ok: 'ok', warn: 'warn', bad: 'down' } as const;

export function SlaBox({ items, total, lateTotal, now, generatedAt }: {
  items: SlaIncidentRow[] | null | undefined;
  /** Total de abertos e de vencidos (a lista vem limitada a 5); sem eles, conta só a lista. */
  total?: number | null;
  lateTotal?: number | null;
  now: number;
  /** Quando o painel foi montado no servidor: base dos relógios entre uma atualização e outra. */
  generatedAt?: string | null;
}) {
  // Desligado (null) ou sem incidente aberto: o quadro não aparece.
  if (!items || items.length === 0) return null;
  const fetchedAt = generatedAt ? new Date(generatedAt).getTime() : now;
  const rows = items.map((i) => {
    const due = dueText(i.dueAt, now);
    const late = i.outcome === 'OpenLate' || due.late;
    const used = deadlineUsed(i, now, fetchedAt);
    const tone = used != null ? ZONE_TONE[clockZone(used)] : late ? 'down' : 'ok';
    return { i, due, late, used, tone };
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
        {rows.map(({ i, due, used, tone }) => (
          <div key={i.id} className="sla-tv-row">
            <DeadlineClock used={used} className="sla-tv-dial" />
            <div className="sla-tv-text">
              <div className="sla-tv-line">
                <span className={`sev ${LEVEL_CLASS[i.level]}`}>{LEVEL_LABELS[i.level].toUpperCase()}</span>
                <span className="sla-tv-what" title={`${i.siteName} · ${i.deviceName}`}>
                  <b>{i.siteName.replace(/^Filial\s+/i, '')}</b> · {i.deviceName}
                </span>
              </div>
              <div className="sla-tv-line">
                <span className={`sla-tv-due ${tone}`}>{due.text.replace(/^vence em /, 'faltam ')}</span>
                {used != null && <span className="sla-tv-used">{fmtUsed(used)}</span>}
              </div>
            </div>
          </div>
        ))}
      </section>
    </>
  );
}

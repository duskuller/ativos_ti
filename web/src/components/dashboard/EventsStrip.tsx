// Faixa inferior com os eventos recentes (quedas e voltas).
import type { EventView } from '../../api/types';
import { fmtDuration, fmtTime } from '../../lib/format';
import { deviceTone } from '../../lib/labels';
import { Icon } from '../Icon';
import { statusIcon } from '../StatusBadge';

const eventTime = (e: EventView) => new Date(e.ended && e.endedAt ? e.endedAt : e.at).getTime();

/** " (fora por 12 min)" — omitido quando a queda durou menos de 5 s (evita "0 s"). */
function backAfter(at: string, endedAt: string) {
  const secs = (new Date(endedAt).getTime() - new Date(at).getTime()) / 1000;
  return secs < 5 ? '' : ` (ficou fora ${fmtDuration(secs)})`;
}

export function EventsStrip({ events }: { events: EventView[] }) {
  const sorted = [...events].sort((a, b) => eventTime(b) - eventTime(a)).slice(0, 12);
  return (
    <footer className="events-strip" aria-label="Eventos recentes">
      <span className="events-title"><Icon name="activity" size={16} /> Eventos recentes</span>
      <div className="events-list">
        {sorted.length === 0 && <span className="muted">Nenhum evento recente.</span>}
        {sorted.map((e, i) => (
          <span key={`${e.at}-${e.deviceName}-${i}`} className={`event ${e.ended ? 'tone-ok' : `tone-${deviceTone(e.status)}`}`}>
            <span className="event-time">{fmtTime(e.ended && e.endedAt ? e.endedAt : e.at)}</span>
            <Icon name={e.ended ? 'checkCircle' : statusIcon(e.status)} size={15} className="event-icon" />
            <span className="event-what">
              <b>{e.siteName}</b> · {e.deviceName}
              {e.ended ? (
                <span className="event-ok"> — voltou{e.endedAt ? backAfter(e.at, e.endedAt) : ''}</span>
              ) : (
                e.reason && <span className="event-reason"> — {e.reason}</span>
              )}
            </span>
          </span>
        ))}
      </div>
    </footer>
  );
}

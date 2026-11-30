// Faixa inferior com os eventos recentes (quedas e voltas).
import type { EventView } from '../../api/types';
import { fmtDuration, fmtTime } from '../../lib/format';
import { deviceTone } from '../../lib/labels';
import { Icon } from '../Icon';
import { statusIcon } from '../StatusBadge';

const eventTime = (e: EventView) => new Date(e.ended && e.endedAt ? e.endedAt : e.at).getTime();

export function EventsStrip({ events }: { events: EventView[] }) {
  const sorted = [...events].sort((a, b) => eventTime(b) - eventTime(a)).slice(0, 12);
  return (
    <footer className="events-strip">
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
                <span className="event-ok"> — voltou{e.endedAt ? ` (${fmtDuration((new Date(e.endedAt).getTime() - new Date(e.at).getTime()) / 1000)})` : ''}</span>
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

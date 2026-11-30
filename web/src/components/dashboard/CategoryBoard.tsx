// Quadro de uma categoria (Links, Impressoras, ...) agregando todas as unidades.
import { useEffect, useRef, useState, type RefObject } from 'react';
import type { CategoryView } from '../../api/types';
import { fmtAgo } from '../../lib/format';
import { Icon } from '../Icon';
import { statusIcon } from '../StatusBadge';
import { useAutoScroll } from './useAutoScroll';

export function boardTone(c: CategoryView): 'ok' | 'warn' | 'down' | 'unknown' {
  if (c.items.some((i) => i.status === 'Down')) return 'down';
  if (c.problems > 0 || c.items.length > 0) return 'warn';
  if (c.total > 0 && c.unreachable === c.total) return 'unknown';
  return 'ok';
}

export function CategoryBoard({ cat, now, tv, grow = 0 }: { cat: CategoryView; now: number; tv: boolean; grow?: number }) {
  const tone = boardTone(cat);
  const listRef = useRef<HTMLUListElement>(null);
  useAutoScroll(listRef, tv && cat.items.length > 0);
  const overflowing = useOverflow(listRef, cat.items.length);

  // Down primeiro, depois críticos, depois mais antigos.
  const items = [...cat.items].sort((a, b) =>
    rank(a.status) - rank(b.status) ||
    Number(b.isCritical) - Number(a.isCritical) ||
    a.since.localeCompare(b.since));

  return (
    <section className={`board tone-${tone}`} aria-label={cat.label} style={{ flex: grow > 0 ? `${grow} 1 0` : '0.01 0 auto' }}>
      <div className="board-head">
        <span className="board-status-icon">
          <Icon name={tone === 'ok' ? 'checkCircle' : tone === 'down' ? 'xCircle' : tone === 'warn' ? 'alert' : 'wifiOff'} size={22} />
        </span>
        <h3 className="board-title">{cat.label}</h3>
        <span className="board-count"><b>{cat.up}</b>/{cat.total}</span>
      </div>

      {items.length === 0 ? (
        <div className="board-ok">
          <Icon name="check" size={20} />
          {tone === 'unknown' ? 'Sem acesso' : 'Todos operando'}
        </div>
      ) : (
        <ul className={`board-items${overflowing ? ' overflowing' : ''}`} ref={listRef}>
          {items.map((p) => (
            <li key={p.deviceId} className={`problem tone-${p.status === 'Down' ? 'down' : 'warn'}`}>
              <Icon name={statusIcon(p.status)} size={18} className="problem-icon" />
              <div className="problem-body">
                <div className="problem-where">{p.siteName}{p.sector ? ` – ${p.sector}` : ''}</div>
                <div className="problem-device">
                  {p.deviceName} <span className="mono">{p.ip}</span>
                </div>
                {p.reason && <div className="problem-reason">{p.reason}</div>}
              </div>
              <div className="problem-side">
                <span className="problem-ago">{fmtAgo(p.since, now)}</span>
                {p.isCritical && <span className="tag-critical">CRÍTICO</span>}
              </div>
            </li>
          ))}
        </ul>
      )}

      {cat.unreachable > 0 && (
        <div className="board-foot"><Icon name="wifiOff" size={13} /> {cat.unreachable} sem acesso (link fora)</div>
      )}
    </section>
  );
}

function rank(s: string) {
  return s === 'Down' ? 0 : s === 'Degraded' ? 1 : 2;
}

/** true quando a lista não cabe no quadro (mostra um degradê indicando que há mais itens). */
function useOverflow(ref: RefObject<HTMLElement>, dep: unknown) {
  const [over, setOver] = useState(false);
  useEffect(() => {
    const el = ref.current;
    if (!el) { setOver(false); return; }
    const check = () => setOver(el.scrollHeight - el.clientHeight > 4);
    check();
    const ro = new ResizeObserver(check);
    ro.observe(el);
    return () => ro.disconnect();
  }, [ref, dep]);
  return over;
}

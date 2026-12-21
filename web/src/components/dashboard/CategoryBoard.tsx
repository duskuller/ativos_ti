// Quadro de uma categoria (Links, Impressoras, ...) agregando todas as unidades.
// Na TV ninguém passa o mouse: filial, setor, equipamento, IP e motivo aparecem por inteiro.
import { useEffect, useRef, useState, type RefObject } from 'react';
import { MaintTag } from './BackupNote';
import { Link } from 'react-router-dom';
import type { CategoryView } from '../../api/types';
import { fmtAgo } from '../../lib/format';
import { GroupIcon, Icon } from '../Icon';
import { CATEGORY_ICONS } from '../../lib/labels';
import { statusIcon } from '../StatusBadge';
import { useAutoScroll } from './useAutoScroll';

export function boardTone(c: CategoryView): 'ok' | 'warn' | 'down' | 'unknown' {
  if (c.items.some((i) => i.status === 'Down')) return 'down';
  if (c.problems > 0 || c.items.length > 0) return 'warn';
  if (c.total > 0 && c.unreachable === c.total) return 'unknown';
  return 'ok';
}

export function CategoryBoard({ cat, now, tv }: { cat: CategoryView; now: number; tv: boolean }) {
  const tone = boardTone(cat);
  const listRef = useRef<HTMLUListElement>(null);
  useAutoScroll(listRef, tv && cat.items.length > 0);
  const overflowing = useOverflow(listRef, cat.items.length);

  // Down primeiro, depois críticos, depois mais antigos.
  const items = [...cat.items].sort((a, b) =>
    rank(a.status) - rank(b.status) ||
    Number(b.isCritical) - Number(a.isCritical) ||
    a.since.localeCompare(b.since));

  // Quadros com 1 item não encolhem (o único problema sempre aparece inteiro);
  // os maiores encolhem e rolam sozinhos.
  const style = { flex: `1 ${Math.max(0, items.length - 1)} auto` };

  return (
    <section className={`board tone-${tone}`} aria-label={cat.label} style={style}>
      <div className="board-head">
        <span className="board-status-icon">
          <Icon name={tone === 'down' ? 'xCircle' : 'alert'} size={22} />
        </span>
        <GroupIcon icon={cat.icon ?? CATEGORY_ICONS[cat.category]} className="board-cat-icon" />
        <h3 className="board-title">{cat.label}</h3>
        <span className="board-count" title={`${cat.up} de ${cat.total} operando`}><b>{cat.up}</b>/{cat.total}</span>
      </div>

      <ul className={`board-items${overflowing ? ' overflowing' : ''}`} ref={listRef}>
        {items.map((p) => (
          <li key={p.deviceId} className={`problem tone-${p.status === 'Down' ? 'down' : 'warn'}${p.isCritical ? ' critical' : ''}`}>
            <Icon name={statusIcon(p.status)} size={18} className="problem-icon" title={p.status === 'Down' ? 'Fora' : 'Com alerta'} />
            <div className="problem-where">
              {tv ? p.siteName : <Link to={`/unidades/${p.siteId}`} className="problem-link" title="Ver a filial">{p.siteName}</Link>}
              {p.sector ? <span className="problem-sector"> – {p.sector}</span> : null}
            </div>
            <div className="problem-side">
              <MaintTag until={p.maintenanceUntil} />
              {p.isCritical && <span className="tag-critical">CRÍTICO</span>}
              <span className="problem-ago">{fmtAgo(p.since, now)}</span>
            </div>
            <div className="problem-device">
              {p.deviceName} <span className="mono">{p.ip}</span>
            </div>
            {p.reason && <div className="problem-reason" title={tv ? undefined : p.reason}>{p.reason}</div>}
          </li>
        ))}
      </ul>

      {cat.unreachable > 0 && (
        <div className="board-foot"><Icon name="wifiOff" size={13} /> + {cat.unreachable} sem acesso (atrás de link fora)</div>
      )}
    </section>
  );
}

/** Categorias sem problema: blocos compactos ("Switches 24/24 ✓"). */
export function OkTiles({ cats }: { cats: CategoryView[] }) {
  return (
    <div className="ok-tiles" aria-label="Categorias sem problema">
      {cats.map((c) => {
        const tone = boardTone(c);
        return (
          <div key={c.key ?? c.category} className={`ok-tile tone-${tone}`}>
            <GroupIcon icon={c.icon ?? CATEGORY_ICONS[c.category]} size={20} className="ok-tile-icon" />
            <span className="ok-tile-label">{c.label}</span>
            <span className="ok-tile-count"><b>{c.up}</b>/{c.total}</span>
            <span className="ok-tile-sub">
              {tone === 'unknown'
                ? 'sem acesso'
                : c.unreachable > 0 ? `ok · ${c.unreachable} sem acesso` : 'todos ok'}
            </span>
          </div>
        );
      })}
    </div>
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

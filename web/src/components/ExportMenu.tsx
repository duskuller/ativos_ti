// Botão "Exportar" com as opções de arquivo (Excel / CSV).
import { useEffect, useRef, useState } from 'react';
import { Icon } from './Icon';

export interface ExportOption { label: string; hint?: string; run: () => void }

export function ExportMenu({ options, disabled }: { options: ExportOption[]; disabled?: boolean }) {
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent | KeyboardEvent) => {
      if (e instanceof KeyboardEvent ? e.key === 'Escape' : !ref.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('mousedown', close);
    document.addEventListener('keydown', close);
    return () => { document.removeEventListener('mousedown', close); document.removeEventListener('keydown', close); };
  }, [open]);
  return (
    <div className="export-menu" ref={ref}>
      <button className="btn btn-secondary" onClick={() => setOpen((o) => !o)} disabled={disabled} aria-haspopup="menu" aria-expanded={open}>
        <Icon name="download" size={15} /> Exportar <Icon name="chevronDown" size={14} />
      </button>
      {open && (
        <div className="export-menu-list" role="menu">
          {options.map((o) => (
            <button key={o.label} role="menuitem" onClick={() => { setOpen(false); o.run(); }}>
              <span>{o.label}</span>
              {o.hint && <small>{o.hint}</small>}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

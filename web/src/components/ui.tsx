// Peças de interface reutilizáveis nas telas de administração.
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Icon } from './Icon';

export function PageHeader({ title, subtitle, actions }: { title: string; subtitle?: ReactNode; actions?: ReactNode }) {
  return (
    <div className="page-header">
      <div>
        <h1>{title}</h1>
        {subtitle && <p className="page-subtitle">{subtitle}</p>}
      </div>
      {actions && <div className="page-actions">{actions}</div>}
    </div>
  );
}

/**
 * Painel lateral (drawer) para formulários. Fecha com Esc.
 * `error` aparece fixo logo acima dos botões (sempre visível, mesmo com o formulário rolado).
 */
export function Drawer({ title, onClose, children, footer, wide, error }: {
  title: string; onClose: () => void; children: ReactNode; footer?: ReactNode; wide?: boolean; error?: string | null;
}) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    // Esc fecha só o painel de cima (um painel pode abrir outro por cima, ex.: "Configurar nobreak").
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      const all = document.querySelectorAll('.drawer-backdrop');
      if (all[all.length - 1] === ref.current) onClose();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);
  return (
    <div ref={ref} className="drawer-backdrop" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      <div className={`drawer${wide ? ' wide' : ''}`} role="dialog" aria-modal="true" aria-label={title}>
        <div className="drawer-head">
          <h2>{title}</h2>
          <button className="icon-btn" onClick={onClose} aria-label="Fechar"><Icon name="x" /></button>
        </div>
        <div className="drawer-body">{children}</div>
        {error && (
          <div className="drawer-error" role="alert">
            <Icon name="alert" size={16} /> <span>{error}</span>
          </div>
        )}
        {footer && <div className="drawer-foot">{footer}</div>}
      </div>
    </div>
  );
}

export function Field({ label, help, children, className }: { label: string; help?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <label className={`field ${className ?? ''}`}>
      <span>{label}</span>
      {children}
      {help && <small className="help">{help}</small>}
    </label>
  );
}

export function Check({ label, help, checked, onChange }: { label: string; help?: ReactNode; checked: boolean; onChange: (v: boolean) => void }) {
  return (
    <label className="check">
      <input type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} />
      <span>
        {label}
        {help && <small className="help">{help}</small>}
      </span>
    </label>
  );
}

export function CopyButton({ text, label = 'Copiar' }: { text: string; label?: string }) {
  const [done, setDone] = useState(false);
  async function copy() {
    try {
      await navigator.clipboard.writeText(text);
    } catch {
      // Fallback para HTTP sem permissão de clipboard.
      const ta = document.createElement('textarea');
      ta.value = text;
      document.body.appendChild(ta);
      ta.select();
      document.execCommand('copy');
      ta.remove();
    }
    setDone(true);
    window.setTimeout(() => setDone(false), 2000);
  }
  return (
    <button type="button" className="btn btn-secondary" onClick={copy}>
      <Icon name={done ? 'check' : 'copy'} size={16} /> {done ? 'Copiado!' : label}
    </button>
  );
}

export function Loading({ text = 'Carregando…' }: { text?: string }) {
  return <div className="loading" role="status"><Icon name="refresh" className="spin" size={16} /> {text}</div>;
}

export function ErrorBox({ error, onRetry }: { error: string; onRetry?: () => void }) {
  return (
    <div className="alert alert-down" role="alert">
      <Icon name="alert" size={16} /> {error}
      {onRetry && <button className="btn btn-link" onClick={onRetry}>Tentar de novo</button>}
    </div>
  );
}

export function EmptyState({ icon = 'info', title, children, action }: {
  icon?: Parameters<typeof Icon>[0]['name']; title: string; children?: ReactNode; action?: ReactNode;
}) {
  return (
    <div className="empty">
      <Icon name={icon} size={32} />
      <h3>{title}</h3>
      {children && <div className="empty-body">{children}</div>}
      {action && <div className="empty-action">{action}</div>}
    </div>
  );
}

/** Barra horizontal de porcentagem (toner, disponibilidade). */
export function PercentBar({ percent, tone }: { percent: number | null; tone?: 'ok' | 'warn' | 'down' | 'unknown' }) {
  const p = percent == null ? null : Math.max(0, Math.min(100, percent));
  const t = tone ?? (p == null ? 'unknown' : p < 10 ? 'down' : p < 25 ? 'warn' : 'ok');
  return (
    <div className="pbar">
      <div className={`pbar-fill tone-bg-${t}`} style={{ width: `${p ?? 0}%` }} />
    </div>
  );
}

/** Interruptor liga/desliga (role="switch"); o texto vai no aria-label. */
export function Switch({ checked, onChange, label, disabled }: { checked: boolean; onChange: (v: boolean) => void; label: string; disabled?: boolean }) {
  return (
    <span className="switch">
      <input type="checkbox" role="switch" checked={checked} disabled={disabled} aria-label={label} onChange={(e) => onChange(e.target.checked)} />
      <span className="switch-track" aria-hidden />
    </span>
  );
}

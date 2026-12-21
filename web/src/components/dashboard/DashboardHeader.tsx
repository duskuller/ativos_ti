// Barra do topo do painel: marca, manchete grande, seletor de visão e relógio.
import { useEffect, useState, type ReactNode } from 'react';
import type { RealtimeState } from '../../realtime';
import { Icon } from '../Icon';
import { BrandMark } from '../../lib/branding';

export type DashView = 'destaques' | 'completa' | 'mapa' | 'wifi';

export const VIEWS: { key: DashView; label: string }[] = [
  { key: 'destaques', label: 'Destaques' },
  { key: 'completa', label: 'Completa' },
  { key: 'mapa', label: 'Mapa' },
  { key: 'wifi', label: 'Wi\u2011Fi' },
];

interface Props {
  tenantName: string;
  storeCount: number;
  headline: ReactNode;
  calm: boolean;
  view: DashView;
  onView: (v: DashView) => void;
  connection: RealtimeState;
  /** Algo a mais ao lado do seletor de visão (na TV: o botão de modo claro/escuro). */
  extra?: ReactNode;
  /** Visão "Wi-Fi" só aparece quando alguma planta tem antena posicionada. */
  wifi?: boolean;
}

export function TopBar({ tenantName, storeCount, headline, calm, view, onView, connection, extra, wifi }: Props) {
  return (
    <header className="topbar">
      <div className="brand">
        <BrandMark size={40} className="logo" />
        <div className="brand-text">
          <div className="brand-name">Ativos TI</div>
          <div className="brand-sub">{tenantName} · {storeCount} {storeCount === 1 ? 'filial' : 'filiais'}</div>
        </div>
      </div>
      <h1 className={`headline${calm ? ' calm' : ''}`} aria-live="polite">{headline}</h1>
      <div className="top-right">
        <div className="seg" role="group" aria-label="Visão do painel">
          {VIEWS.filter((v) => v.key !== 'wifi' || wifi || view === 'wifi').map((v) => (
            <button key={v.key} type="button" aria-pressed={view === v.key} onClick={() => onView(v.key)}>{v.label}</button>
          ))}
        </div>
        {extra}
        <Clock connection={connection} />
      </div>
    </header>
  );
}

function Clock({ connection }: { connection: RealtimeState }) {
  const [now, setNow] = useState(() => new Date());
  useEffect(() => {
    const id = window.setInterval(() => setNow(new Date()), 1000);
    return () => window.clearInterval(id);
  }, []);
  return (
    <div className="clock">
      <div className="clock-time">{now.toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' })}</div>
      <div className="clock-date">
        {connection === 'reconnecting'
          ? <span className="reconnecting" role="status"><Icon name="refresh" className="spin" /> reconectando…</span>
          : now.toLocaleDateString('pt-BR', { weekday: 'long', day: 'numeric', month: 'long' })}
      </div>
    </div>
  );
}

/** Marca do Ativos TI: quadrado escuro arredondado com a rede em traço branco. */
export function Logo({ size = 34 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 40 40" aria-hidden className="logo">
      <rect width="40" height="40" rx="11" fill="#1d1d1f" />
      <g transform="translate(9 9) scale(0.9167)" fill="none" stroke="#fff" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round">
        <circle cx="12" cy="5" r="2.2" /><circle cx="5" cy="18" r="2.2" /><circle cx="19" cy="18" r="2.2" />
        <path d="M11 7 6 16M13 7l5 9M7.5 18h9" />
      </g>
    </svg>
  );
}

// Cabeçalho do painel: marca, empresa, totais grandes, relógio e indicador do agente.
import { useEffect, useState } from 'react';
import type { DashboardSnapshot } from '../../api/types';
import type { RealtimeState } from '../../realtime';
import { Icon } from '../Icon';

interface Props {
  snapshot: DashboardSnapshot;
  connection: RealtimeState;
  tv: boolean;
}

export function DashboardHeader({ snapshot, connection, tv }: Props) {
  const { totals, agent } = snapshot;
  const agentOk = agent.anyAgent && agent.online;

  return (
    <header className="dash-header">
      <div className="dash-brand">
        {tv && <Logo />}
        <div className="dash-brand-text">
          {tv && <span className="dash-product">Ativos TI</span>}
          <span className="dash-tenant">{snapshot.tenantName}</span>
        </div>
      </div>

      <div className="dash-totals">
        <Total tone="ok" icon="checkCircle" value={totals.up} label={totals.up === 1 ? 'equipamento ok' : 'equipamentos ok'} />
        <Total tone={totals.problems > 0 ? 'down' : 'muted'} icon={totals.problems > 0 ? 'alert' : 'check'} value={totals.problems} label="com problema" />
        <Total tone={totals.unreachable > 0 ? 'unknown' : 'muted'} icon="wifiOff" value={totals.unreachable} label="sem acesso" />
        <Total tone={totals.sitesLinkDown > 0 ? 'down' : 'muted'} icon="building" value={totals.sitesLinkDown} label={totals.sitesLinkDown === 1 ? 'unidade com link fora' : 'unidades com link fora'} />
      </div>

      <div className="dash-right">
        <div className={`agent-pill ${agentOk ? 'ok' : 'down'}`} role="status" title={agent.lastSeen ? `Último sinal: ${new Date(agent.lastSeen).toLocaleString('pt-BR')}` : undefined}>
          <span className="dot" aria-hidden />
          {agentOk ? 'Monitorando' : agent.anyAgent ? 'Agente parado' : 'Sem agente'}
        </div>
        {connection === 'reconnecting' && (
          <div className="reconnecting" role="status">
            <Icon name="refresh" size={14} className="spin" /> reconectando…
          </div>
        )}
        <Clock />
      </div>
    </header>
  );
}

function Total({ tone, icon, value, label }: { tone: string; icon: 'checkCircle' | 'alert' | 'check' | 'wifiOff' | 'building'; value: number; label: string }) {
  return (
    <div className={`total tone-${tone}`} role="group" aria-label={`${value} ${label}`}>
      <Icon name={icon} size={22} className="total-icon" />
      <span className="total-value">{value}</span>
      <span className="total-label">{label}</span>
    </div>
  );
}

function Clock() {
  const [now, setNow] = useState(() => new Date());
  useEffect(() => {
    const id = window.setInterval(() => setNow(new Date()), 1000);
    return () => window.clearInterval(id);
  }, []);
  return (
    <div className="clock">
      <span className="clock-time">{now.toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' })}<small>:{String(now.getSeconds()).padStart(2, '0')}</small></span>
      <span className="clock-date">{capitalize(now.toLocaleDateString('pt-BR', { weekday: 'short', day: '2-digit', month: 'short' }).replace(/\./g, ''))}</span>
    </div>
  );
}

const capitalize = (t: string) => t.charAt(0).toUpperCase() + t.slice(1);

export function Logo({ size = 34 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 32 32" aria-hidden className="logo">
      <rect width="32" height="32" rx="8" fill="#16223d" />
      <path d="M8 22 L16 10 L24 20" stroke="#38bdf8" strokeWidth="2.5" fill="none" strokeLinecap="round" />
      <circle cx="8" cy="22" r="3.5" fill="#22c55e" />
      <circle cx="16" cy="10" r="3.5" fill="#38bdf8" />
      <circle cx="24" cy="20" r="3.5" fill="#f59e0b" />
    </svg>
  );
}

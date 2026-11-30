// Faixa de alerta quando o agente coletor parou ou não existe ("verde enganoso" nunca).
import { Link } from 'react-router-dom';
import type { DashboardSnapshot } from '../../api/types';
import { fmtAgo, fmtTime } from '../../lib/format';
import { Icon } from '../Icon';

export function AgentBanner({ agent, now, tv }: { agent: DashboardSnapshot['agent']; now: number; tv: boolean }) {
  if (agent.anyAgent && !agent.online) {
    return (
      <div className="banner banner-down" role="alert">
        <Icon name="alert" size={28} />
        <div>
          <strong>MONITORAMENTO PARADO</strong> — o agente coletor não envia sinal
          {agent.lastSeen ? <> desde {fmtTime(agent.lastSeen)} ({fmtAgo(agent.lastSeen, now)})</> : null}.
          <span className="banner-sub"> Os status abaixo podem estar desatualizados.</span>
        </div>
      </div>
    );
  }
  if (!agent.anyAgent) {
    return (
      <div className="banner banner-warn" role="alert">
        <Icon name="info" size={24} />
        <div>
          <strong>Nenhum agente instalado</strong> — sem agente coletor, nada está sendo monitorado.
          {!tv && <> <Link to="/cadastro/agentes">Cadastrar agente</Link></>}
        </div>
      </div>
    );
  }
  return null;
}

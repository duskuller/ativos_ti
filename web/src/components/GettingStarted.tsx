// "Primeiros passos": checklist no painel do admin até a configuração inicial ficar completa.
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../api';
import { useAsync } from '../lib/useAsync';
import { Icon } from './Icon';

const HIDE_KEY = 'netmap.gettingStarted.hidden';
export const TV_DONE_KEY = 'netmap.tvLinkUsed';

function readFlag(key: string) {
  try { return localStorage.getItem(key) === '1'; } catch { return false; }
}
export function setFlag(key: string) {
  try { localStorage.setItem(key, '1'); } catch { /* navegador sem armazenamento: ignora */ }
}

export function GettingStarted() {
  const [hidden, setHidden] = useState(() => readFlag(HIDE_KEY));
  const data = useAsync(async () => {
    const [sites, devices, agents, channels] = await Promise.all([
      api.sites.list(), api.devices.list(), api.agents.list(), api.channels.list(),
    ]);
    return { sites, devices, agents, channels };
  });

  if (hidden || !data.data) return null;
  const { sites, devices, agents, channels } = data.data;
  const sitesWithDevices = sites.filter((s) => s.deviceCount > 0);
  // Cada filial com equipamentos tem ao menos um link marcado ("Link da filial" no equipamento).
  const linksOk = sitesWithDevices.length > 0 && sitesWithDevices.every((s) =>
    devices.some((d) => d.siteId === s.id && d.isGateway));

  const steps = [
    { done: sites.length > 0, label: 'Cadastrar a matriz e as filiais', to: '/cadastro/unidades' },
    { done: devices.length > 0, label: 'Cadastrar os equipamentos (nome + IP)', to: '/cadastro/equipamentos?novo=1' },
    { done: linksOk, label: 'Marcar o link (principal e backup) de cada filial', to: '/cadastro/equipamentos' },
    { done: agents.some((a) => a.online), label: agents.length > 0 ? 'Instalar o agente (aguardando o primeiro sinal)' : 'Gerar a chave e instalar o agente', to: '/cadastro/agentes' },
    { done: channels.length > 0, label: 'Configurar avisos (e-mail, Teams ou Telegram)', to: '/cadastro/avisos' },
    { done: readFlag(TV_DONE_KEY), label: 'Abrir o painel na TV', to: '/configuracoes' },
  ];
  const doneCount = steps.filter((s) => s.done).length;
  if (doneCount === steps.length) return null;
  const next = steps.findIndex((s) => !s.done);

  return (
    <section className="getting-started" aria-label="Primeiros passos">
      <div className="gs-head">
        <strong>Primeiros passos</strong>
        <span className="muted">{doneCount} de {steps.length} concluídos</span>
        <div className="gs-progress" aria-hidden><div style={{ width: `${(doneCount / steps.length) * 100}%` }} /></div>
        <button className="btn-link small" onClick={() => { setFlag(HIDE_KEY); setHidden(true); }}>Ocultar</button>
      </div>
      <ol className="gs-steps">
        {steps.map((s, i) => (
          <li key={i} className={s.done ? 'done' : i === next ? 'next' : ''}>
            <Link to={s.to}>
              <span className="gs-num">{s.done ? <Icon name="check" size={13} /> : i + 1}</span>
              <span>{s.label}</span>
              {s.done && <span className="sr-only"> (concluído)</span>}
            </Link>
          </li>
        ))}
      </ol>
    </section>
  );
}

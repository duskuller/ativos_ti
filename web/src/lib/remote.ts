// Coluna "Acesso remoto" em Equipamentos.
import type { DeviceCategory, RemoteSessionResult, RemoteSummary } from '../api/types';
import { fmtAgo } from './format';

const COMPUTERS: DeviceCategory[] = ['Desktop', 'Notebook', 'Server'];

export type RemoteCellKind = 'connect' | 'offline' | 'inuse' | 'none' | 'na' | 'unavailable';

/** connect = botão Conectar; inuse = alguém já está na tela; offline/none/unavailable = sem botão; na = não é computador.
 *  problem = o serviço de acesso remoto do servidor não responde: o último estado salvo não vale (nada de "Online" falso). */
export function remoteCell(category: DeviceCategory, s: RemoteSummary | null | undefined, now: number, problem?: string | null): { kind: RemoteCellKind; text: string } {
  if (problem && (s || COMPUTERS.includes(category))) return { kind: 'unavailable', text: 'Acesso remoto indisponível' };
  if (!s) return COMPUTERS.includes(category) ? { kind: 'none', text: 'Agente remoto não instalado' } : { kind: 'na', text: '—' };
  if (s.inUseBy) return { kind: 'inuse', text: `Em uso por ${s.inUseBy}` };
  if (!s.online) return { kind: 'offline', text: s.lastSeenAt ? `Offline ${fmtAgo(s.lastSeenAt, now)}` : 'Offline' };
  return { kind: 'connect', text: s.loggedUser ? `Online · ${s.loggedUser}` : 'Online · ninguém logado' };
}

export const REMOTE_RESULT_LABELS: Record<RemoteSessionResult, string> = {
  Requested: 'Aguardando', Active: 'Ativa', Accepted: 'Permitido', Refused: 'Recusado ou não iniciado', Ended: 'Encerrada', Failed: 'Falhou',
};

/** Abre a aba antes da chamada (senão o navegador bloqueia como pop-up) e depois manda para a URL de login. */
export async function openRemoteSession(getUrl: () => Promise<{ url: string }>): Promise<void> {
  const tab = window.open('about:blank', '_blank');
  try {
    const { url } = await getUrl();
    if (tab) { tab.opener = null; tab.location.href = url; } else window.location.href = url;
  } catch (e) {
    tab?.close();
    throw e;
  }
}

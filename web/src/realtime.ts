// Conexão SignalR com o hub /hubs/status (evento "snapshot").
import * as signalR from '@microsoft/signalr';
import type { DashboardSnapshot } from './api/types';

export type RealtimeState = 'connecting' | 'connected' | 'reconnecting' | 'disconnected';

export interface RealtimeHandlers {
  onSnapshot: (s: DashboardSnapshot) => void;
  onState: (s: RealtimeState) => void;
  /** Chamado após reconectar (o app deve buscar o snapshot de novo). */
  onReconnected: () => void;
}

/** Inicia a conexão e retorna uma função para encerrá-la. */
export function connectStatusHub(h: RealtimeHandlers): () => void {
  const conn = new signalR.HubConnectionBuilder()
    .withUrl('/hubs/status', { withCredentials: true })
    // Tenta para sempre: 0s, 2s, 5s, 10s e depois a cada 15s.
    .withAutomaticReconnect({
      nextRetryDelayInMilliseconds: (ctx) => [0, 2000, 5000, 10000][ctx.previousRetryCount] ?? 15000,
    })
    .configureLogging(signalR.LogLevel.Warning)
    .build();

  let stopped = false;
  let retryTimer: number | undefined;

  conn.on('snapshot', (s: DashboardSnapshot) => h.onSnapshot(s));
  conn.onreconnecting(() => h.onState('reconnecting'));
  conn.onreconnected(() => {
    h.onState('connected');
    h.onReconnected();
  });
  // withAutomaticReconnect desiste após falhar; e o start inicial não é re-tentado.
  // Nesses casos, recomeçamos manualmente.
  conn.onclose(() => {
    if (stopped) return;
    h.onState('reconnecting');
    scheduleStart(5000);
  });

  async function start() {
    if (stopped) return;
    try {
      await conn.start();
      h.onState('connected');
      h.onReconnected();
    } catch {
      h.onState('reconnecting');
      scheduleStart(5000);
    }
  }

  function scheduleStart(ms: number) {
    window.clearTimeout(retryTimer);
    retryTimer = window.setTimeout(() => void start(), ms);
  }

  h.onState('connecting');
  void start();

  return () => {
    stopped = true;
    window.clearTimeout(retryTimer);
    void conn.stop();
  };
}

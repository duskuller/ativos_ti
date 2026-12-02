// Estado do painel: GET /api/dashboard + SignalR "snapshot" (ou mock com ?mock=1).
import { useCallback, useEffect, useRef, useState } from 'react';
import { api, ApiError, errorMessage, type DashboardSnapshot } from '../api';
import { connectStatusHub, type RealtimeState } from '../realtime';
import { buildDemoSnapshot } from '../mock/demoSnapshot';

export interface DashboardState {
  snapshot: DashboardSnapshot | null;
  error: string | null;
  connection: RealtimeState;
  /** true quando a API respondeu 401 (sem login e sem chave de TV válida). */
  unauthorized: boolean;
}

export function useDashboard(): DashboardState {
  const params = new URLSearchParams(window.location.search);
  const mock = params.get('mock') === '1';
  const agentMode = params.get('agent');
  const scenario = params.get('cenario');

  const [snapshot, setSnapshot] = useState<DashboardSnapshot | null>(() => (mock ? buildDemoSnapshot(agentMode, scenario) : null));
  const [error, setError] = useState<string | null>(null);
  const [connection, setConnection] = useState<RealtimeState>(mock ? 'connected' : 'connecting');
  const [unauthorized, setUnauthorized] = useState(false);
  const alive = useRef(true);

  const fetchSnapshot = useCallback(async () => {
    try {
      const s = await api.dashboard();
      if (!alive.current) return;
      setSnapshot(s);
      setError(null);
    } catch (e) {
      if (!alive.current) return;
      if (e instanceof ApiError && e.status === 401) setUnauthorized(true);
      else setError(errorMessage(e));
    }
  }, []);

  useEffect(() => {
    alive.current = true;
    if (mock) return () => { alive.current = false; };
    void fetchSnapshot();
    const stop = connectStatusHub({
      onSnapshot: (s) => { setSnapshot(s); setError(null); },
      onState: setConnection,
      onReconnected: () => void fetchSnapshot(),
    });
    return () => {
      alive.current = false;
      stop();
    };
  }, [mock, fetchSnapshot]);

  return { snapshot, error, connection, unauthorized };
}

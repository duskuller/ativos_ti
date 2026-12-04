// Contexto de autenticação (cookie) e guarda de rotas de administração.
import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react';
import { Navigate, useLocation } from 'react-router-dom';
import { api, setUnauthorizedHandler, type Me } from './api';
import { applyCategoryLabels } from './lib/labels';

interface AuthState {
  me: Me | null;
  loading: boolean;
  login: (email: string, password: string) => Promise<void>;
  logout: () => Promise<void>;
  refresh: () => Promise<void>;
}

export const PASSWORD_PATH = '/minha-senha';

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [me, setMeState] = useState<Me | null>(null);
  const setMe = useCallback((m: Me | null) => { applyCategoryLabels(m?.categoryLabels); setMeState(m); }, []);
  const [loading, setLoading] = useState(true);

  const refresh = useCallback(async () => {
    try {
      setMe(await api.auth.me());
    } catch {
      setMe(null);
    } finally {
      setLoading(false);
    }
  }, [setMe]);

  useEffect(() => {
    void refresh();
    // Qualquer 401 numa chamada de admin derruba a sessão local → RequireAuth manda para /login.
    setUnauthorizedHandler(() => setMe(null));
    return () => setUnauthorizedHandler(null);
  }, [refresh, setMe]);

  const login = useCallback(async (email: string, password: string) => {
    setMe(await api.auth.login(email, password));
  }, [setMe]);

  const logout = useCallback(async () => {
    try { await api.auth.logout(); } finally { setMe(null); }
  }, [setMe]);

  return <AuthContext.Provider value={{ me, loading, login, logout, refresh }}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthState {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth fora do AuthProvider');
  return ctx;
}

export function RequireAuth({ children }: { children: ReactNode }) {
  const { me, loading } = useAuth();
  const location = useLocation();
  // ?mock=1 permite ver o painel de demonstração sem servidor.
  const mock = new URLSearchParams(location.search).get('mock') === '1';
  if (loading && !mock) return <div className="page-loading">Carregando…</div>;
  if (!me && !mock) {
    const next = location.pathname + location.search;
    return <Navigate to={`/login?next=${encodeURIComponent(next)}`} replace />;
  }
  // Senha inicial da instalação: precisa trocar antes de usar o sistema.
  if (me?.mustChangePassword && location.pathname !== PASSWORD_PATH) return <Navigate to={PASSWORD_PATH} replace />;
  return <>{children}</>;
}

/** Rotas só de administrador: quem tem perfil de visualização volta para o painel. */
export function RequireAdmin({ children }: { children: ReactNode }) {
  const { me } = useAuth();
  if (me && me.role !== 'Admin') return <Navigate to="/" replace />;
  return <>{children}</>;
}

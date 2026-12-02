// Logotipo e nome da empresa (GET /api/branding). Sem logo: usa a marca padrão do Ativos TI.
import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react';
import { api, type Branding } from '../api';
import { Logo } from '../components/dashboard/DashboardHeader';

interface BrandingState extends Branding { refresh: () => Promise<void> }

const Ctx = createContext<BrandingState>({ name: null, logoVersion: null, refresh: async () => undefined });

export function BrandingProvider({ userKey, children }: { userKey: string; children: ReactNode }) {
  const [b, setB] = useState<Branding>({ name: null, logoVersion: null });
  const refresh = useCallback(async () => {
    try { setB(await api.branding.get()); } catch { /* sem marca: usa a padrão */ }
  }, []);
  // Recarrega ao entrar/sair (o logotipo é da empresa do usuário logado).
  useEffect(() => { void refresh(); }, [refresh, userKey]);
  return <Ctx.Provider value={{ ...b, refresh }}>{children}</Ctx.Provider>;
}

export const useBranding = () => useContext(Ctx);

/** Logotipo da empresa (quadro arredondado) ou a marca padrão. */
export function BrandMark({ size = 34, className }: { size?: number; className?: string }) {
  const { logoVersion, name } = useBranding();
  const [broken, setBroken] = useState<number | null>(null);
  if (logoVersion != null && broken !== logoVersion) {
    return (
      <img
        src={api.branding.logoUrl(logoVersion)} alt={name ? `Logotipo ${name}` : 'Logotipo da empresa'}
        className={`brand-logo ${className ?? ''}`} style={{ height: size, maxWidth: size * 4 }}
        onError={() => setBroken(logoVersion)}
      />
    );
  }
  return <Logo size={size} />;
}

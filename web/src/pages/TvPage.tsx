// Painel em tela cheia para a TV do NOC (sem menu). Acesso por link com chave (?k=).
import { useEffect, type ReactNode } from 'react';
import { DashboardView } from '../components/dashboard/DashboardView';
import { Logo } from '../components/dashboard/DashboardHeader';
import { useDashboard } from '../lib/useDashboard';
import { useIdleCursor } from '../lib/useIdleCursor';

export function TvPage() {
  const { snapshot, error, connection, unauthorized } = useDashboard();
  const key = new URLSearchParams(window.location.search).get('k');
  useIdleCursor(3000);

  // Sem cookie de visualização: troca a chave do link por um cookie no servidor.
  useEffect(() => {
    if (unauthorized && key) {
      window.location.replace(`/api/tv/enter?k=${encodeURIComponent(key)}`);
    }
  }, [unauthorized, key]);

  if (unauthorized && !key) {
    return (
      <TvMessage title="Link da TV inválido ou expirado">
        Peça ao administrador um novo link em <b>Configurações → Link da TV</b>.
      </TvMessage>
    );
  }
  if (!snapshot) {
    return <TvMessage title={error ? 'Não foi possível carregar o painel' : 'Carregando painel…'}>{error}</TvMessage>;
  }
  return <DashboardView snapshot={snapshot} connection={connection} tv />;
}

function TvMessage({ title, children }: { title: string; children?: ReactNode }) {
  return (
    <div className="tv-message">
      <Logo size={56} />
      <h1>{title}</h1>
      {children && <p>{children}</p>}
    </div>
  );
}

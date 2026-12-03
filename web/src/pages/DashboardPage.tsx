// Painel dentro do admin ("/"): clicar numa filial abre o detalhe; o admin pode renomear filiais.
import { useNavigate } from 'react-router-dom';
import { DashboardView } from '../components/dashboard/DashboardView';
import { useDashboard } from '../lib/useDashboard';
import { useAuth } from '../auth';
import { GettingStarted } from '../components/GettingStarted';

export function DashboardPage() {
  const { snapshot, error, connection } = useDashboard();
  const navigate = useNavigate();
  const { me } = useAuth();

  if (!snapshot) {
    return <div className="page-loading">{error ? `Não foi possível carregar o painel: ${error}` : 'Carregando painel…'}</div>;
  }
  return (
    <div className="dashboard-host">
      {me?.role === 'Admin' && <GettingStarted />}
      <DashboardView
        snapshot={snapshot}
        connection={connection}
        tv={false}
        canRename={me?.role === 'Admin'}
        siteLink={me?.role === 'Admin' ? (id) => `/unidades/${id}` : undefined}
        onSiteClick={me?.role === 'Admin' ? (s) => navigate(`/unidades/${s.id}`) : undefined}
      />
    </div>
  );
}

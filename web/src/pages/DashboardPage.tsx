// Painel dentro do admin ("/"): clicar numa unidade abre o detalhe.
import { useNavigate } from 'react-router-dom';
import { DashboardView } from '../components/dashboard/DashboardView';
import { useDashboard } from '../lib/useDashboard';

export function DashboardPage() {
  const { snapshot, error, connection } = useDashboard();
  const navigate = useNavigate();

  if (!snapshot) {
    return <div className="page-loading">{error ? `Não foi possível carregar o painel: ${error}` : 'Carregando painel…'}</div>;
  }
  return (
    <div className="dashboard-host">
      <DashboardView
        snapshot={snapshot}
        connection={connection}
        tv={false}
        onSiteClick={(s) => navigate(`/unidades/${s.id}`)}
      />
    </div>
  );
}

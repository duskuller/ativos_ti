// Layout das telas de administração: barra lateral + conteúdo.
import { NavLink, Outlet, useNavigate } from 'react-router-dom';
import { useAuth } from '../auth';
import { Logo } from './dashboard/DashboardHeader';
import { Icon, type IconName } from './Icon';

const NAV: { to: string; label: string; icon: IconName; end?: boolean }[] = [
  { to: '/', label: 'Painel', icon: 'dashboard', end: true },
  { to: '/cadastro/unidades', label: 'Unidades', icon: 'building' },
  { to: '/cadastro/equipamentos', label: 'Equipamentos', icon: 'server' },
  { to: '/historico', label: 'Histórico', icon: 'history' },
  { to: '/cadastro/importar-zabbix', label: 'Importar do Zabbix', icon: 'download' },
  { to: '/cadastro/avisos', label: 'Avisos', icon: 'bell' },
  { to: '/cadastro/agentes', label: 'Agentes', icon: 'cpu' },
  { to: '/configuracoes', label: 'Configurações', icon: 'settings' },
];

export function AdminLayout() {
  const { me, logout } = useAuth();
  const navigate = useNavigate();

  async function handleLogout() {
    await logout();
    navigate('/login', { replace: true });
  }

  return (
    <div className="admin">
      <aside className="sidebar">
        <div className="sidebar-brand">
          <Logo size={30} />
          <div>
            <div className="sidebar-product">Ativos TI</div>
            {me && <div className="sidebar-tenant">{me.tenantName}</div>}
          </div>
        </div>
        <nav className="sidebar-nav">
          {NAV.map((n) => (
            <NavLink key={n.to} to={n.to} end={n.end} className={({ isActive }) => `nav-item${isActive ? ' active' : ''}`}>
              <Icon name={n.icon} size={18} />
              <span>{n.label}</span>
            </NavLink>
          ))}
        </nav>
        <div className="sidebar-foot">
          {me && <div className="sidebar-user" title={me.email}>{me.name}</div>}
          <NavLink to="/minha-senha" className={({ isActive }) => `nav-item${isActive ? ' active' : ''}`}>
            <Icon name="lock" size={18} />
            <span>Minha senha</span>
          </NavLink>
          <button className="nav-item nav-logout" onClick={handleLogout}>
            <Icon name="logout" size={18} />
            <span>Sair</span>
          </button>
        </div>
      </aside>
      <div className="admin-content">
        <Outlet />
      </div>
    </div>
  );
}

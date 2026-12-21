// Layout das telas de administração: barra lateral + conteúdo.
import { NavLink, Outlet, useNavigate } from 'react-router-dom';
import { useAuth } from '../auth';
import { BrandMark, useBranding } from '../lib/branding';
import { Icon, type IconName } from './Icon';
import { ThemeToggle } from './ThemeToggle';

const NAV: { to: string; label: string; icon: IconName; end?: boolean; sub?: boolean; viewer?: boolean }[] = [
  { to: '/', label: 'Painel', icon: 'dashboard', end: true, viewer: true },
  { to: '/cadastro/unidades', label: 'Filiais', icon: 'building' },
  { to: '/cadastro/equipamentos', label: 'Equipamentos', icon: 'cpu' },
  { to: '/servidores', label: 'Servidores', icon: 'server' },
  { to: '/sla', label: 'SLA', icon: 'clock', viewer: true },
  { to: '/historico', label: 'Histórico', icon: 'history' },
  { to: '/relatorios', label: 'Relatórios', icon: 'printer' },
  { to: '/manutencoes', label: 'Manutenções', icon: 'wrench', viewer: true },
  { to: '/garantias', label: 'Garantias e licenças', icon: 'shieldCheck', viewer: true },
  { to: '/cadastro/importar-planilha', label: 'Importar planilha', icon: 'upload' },
  { to: '/cadastro/importar-zabbix', label: 'Importar do Zabbix', icon: 'download' },
  { to: '/cadastro/avisos', label: 'Avisos', icon: 'bell' },
  { to: '/cadastro/agentes', label: 'Agentes', icon: 'activity' },
  { to: '/configuracoes', label: 'Configurações', icon: 'settings', end: true },
  { to: '/configuracoes/usuarios', label: 'Usuários', icon: 'users', sub: true },
  { to: '/configuracoes/email', label: 'E-mail', icon: 'mail', sub: true },
  { to: '/configuracoes/active-directory', label: 'Active Directory', icon: 'network', sub: true },
  { to: '/configuracoes/sla', label: 'SLA', icon: 'clock', sub: true },
  { to: '/configuracoes/operadoras', label: 'Operadoras', icon: 'wifi', sub: true },
  { to: '/configuracoes/computadores', label: 'Computadores (GPO)', icon: 'server', sub: true },
  { to: '/configuracoes/coletor', label: 'Coletor de atualizações', icon: 'download', sub: true },
  { to: '/configuracoes/acesso-remoto', label: 'Acesso remoto', icon: 'lock', sub: true },
  { to: '/configuracoes/antenas', label: 'Antenas (Wi-Fi)', icon: 'wifi', sub: true },
];

export function AdminLayout() {
  const { me, logout } = useAuth();
  const brand = useBranding();
  const navigate = useNavigate();
  const isAdmin = me?.role === 'Admin';

  async function handleLogout() {
    await logout();
    navigate('/login', { replace: true });
  }

  return (
    <div className="admin">
      <aside className="sidebar">
        <div className="sidebar-brand">
          <BrandMark size={30} />
          <div>
            <div className="sidebar-product">Ativos TI</div>
            {me && <div className="sidebar-tenant" title={me.tenantName}>{me.tenantName}</div>}
            {me?.version && <div className="sidebar-version">Versão {me.version}</div>}
          </div>
        </div>
        <nav className="sidebar-nav">
          {NAV.filter((n) => isAdmin || n.viewer).map((n) => (
            <NavLink key={n.to} to={n.to} end={n.end} className={({ isActive }) => `nav-item${n.sub ? ' nav-sub' : ''}${isActive ? ' active' : ''}`}>
              <Icon name={n.icon} size={18} />
              <span>{n.label}</span>
            </NavLink>
          ))}
        </nav>
        <div className="sidebar-foot">
          {me && <div className="sidebar-user" title={me.email}>{me.name}{!isAdmin && <span className="sidebar-role"> · Visualização</span>}</div>}
          <NavLink to="/minha-senha" className={({ isActive }) => `nav-item${isActive ? ' active' : ''}`}>
            <Icon name="lock" size={18} />
            <span>Minha senha</span>
          </NavLink>
          <button className="nav-item nav-logout" onClick={handleLogout}>
            <Icon name="logout" size={18} />
            <span>Sair</span>
          </button>
          {!brand.hideSourceLink && <a className="source-link" href="https://github.com/duskuller/ativos_ti" target="_blank" rel="noopener noreferrer" title="Licença AGPL-3.0">Software livre · código-fonte</a>}
        </div>
      </aside>
      <div className="admin-content">
        <div className="admin-topbar"><ThemeToggle /></div>
        <Outlet />
      </div>
    </div>
  );
}

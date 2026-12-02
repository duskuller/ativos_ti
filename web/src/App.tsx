// Rotas da aplicação.
import { Navigate, Route, Routes } from 'react-router-dom';
import { RequireAuth } from './auth';
import { AdminLayout } from './components/AdminLayout';
import { AgentsPage } from './pages/AgentsPage';
import { ChannelsPage } from './pages/ChannelsPage';
import { DashboardPage } from './pages/DashboardPage';
import { DevicesPage } from './pages/DevicesPage';
import { HistoryPage } from './pages/HistoryPage';
import { LoginPage } from './pages/LoginPage';
import { PasswordPage } from './pages/PasswordPage';
import { SettingsPage } from './pages/SettingsPage';
import { SiteDetailPage } from './pages/SiteDetailPage';
import { SitesPage } from './pages/SitesPage';
import { TvPage } from './pages/TvPage';
import { ZabbixImportPage } from './pages/ZabbixImportPage';

export function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route path="/tv" element={<TvPage />} />
      <Route element={<RequireAuth><AdminLayout /></RequireAuth>}>
        <Route index element={<DashboardPage />} />
        <Route path="/unidades/:id" element={<SiteDetailPage />} />
        <Route path="/cadastro/unidades" element={<SitesPage />} />
        <Route path="/cadastro/equipamentos" element={<DevicesPage />} />
        <Route path="/historico" element={<HistoryPage />} />
        <Route path="/cadastro/importar-zabbix" element={<ZabbixImportPage />} />
        <Route path="/cadastro/avisos" element={<ChannelsPage />} />
        <Route path="/cadastro/agentes" element={<AgentsPage />} />
        <Route path="/configuracoes" element={<SettingsPage />} />
        <Route path="/minha-senha" element={<PasswordPage />} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}

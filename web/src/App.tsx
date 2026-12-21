// Rotas da aplicação.
import { Navigate, Route, Routes } from 'react-router-dom';
import { RequireAdmin, RequireAuth } from './auth';
import { AdminLayout } from './components/AdminLayout';
import { AgentsPage } from './pages/AgentsPage';
import { ChannelsPage } from './pages/ChannelsPage';
import { DashboardPage } from './pages/DashboardPage';
import { DevicesPage } from './pages/DevicesPage';
import { DirectoryPage } from './pages/DirectoryPage';
import { EmailSettingsPage } from './pages/EmailSettingsPage';
import { NetworkScanPage } from './pages/NetworkScanPage';
import { UsersPage } from './pages/UsersPage';
import { ServersPage } from './pages/ServersPage';
import { HistoryPage } from './pages/HistoryPage';
import { LoginPage } from './pages/LoginPage';
import { PasswordPage } from './pages/PasswordPage';
import { SettingsPage } from './pages/SettingsPage';
import { SiteDetailPage } from './pages/SiteDetailPage';
import { SitesPage } from './pages/SitesPage';
import { SlaPage } from './pages/SlaPage';
import { ProvidersPage } from './pages/ProvidersPage';
import { CollectorSettingsPage } from './pages/CollectorSettingsPage';
import { ComputersPage } from './pages/ComputersPage';
import { MaintenancePage } from './pages/MaintenancePage';
import { WarrantyPage } from './pages/WarrantyPage';
import { ReportsPage } from './pages/ReportsPage';
import { RemoteSettingsPage } from './pages/RemoteSettingsPage';
import { WifiSettingsPage } from './pages/WifiSettingsPage';
import { DeviceUpdatesPage } from './pages/DeviceUpdatesPage';
import { SlaSettingsPage } from './pages/SlaSettingsPage';
import { TvPage } from './pages/TvPage';
import { ZabbixImportPage } from './pages/ZabbixImportPage';
import { SpreadsheetImportPage } from './pages/SpreadsheetImportPage';

export function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route path="/tv" element={<TvPage />} />
      <Route element={<RequireAuth><AdminLayout /></RequireAuth>}>
        <Route index element={<DashboardPage />} />
        <Route path="/unidades/:id" element={<RequireAdmin><SiteDetailPage /></RequireAdmin>} />
        <Route path="/cadastro/unidades" element={<RequireAdmin><SitesPage /></RequireAdmin>} />
        <Route path="/cadastro/equipamentos" element={<RequireAdmin><DevicesPage /></RequireAdmin>} />
        <Route path="/servidores" element={<RequireAdmin><ServersPage /></RequireAdmin>} />
        <Route path="/sla" element={<SlaPage />} />
        <Route path="/historico" element={<RequireAdmin><HistoryPage /></RequireAdmin>} />
        <Route path="/relatorios" element={<RequireAdmin><ReportsPage /></RequireAdmin>} />
        <Route path="/manutencoes" element={<MaintenancePage />} />
        <Route path="/garantias" element={<WarrantyPage />} />
        <Route path="/cadastro/importar-zabbix" element={<RequireAdmin><ZabbixImportPage /></RequireAdmin>} />
        <Route path="/cadastro/importar-planilha" element={<RequireAdmin><SpreadsheetImportPage /></RequireAdmin>} />
        <Route path="/cadastro/avisos" element={<RequireAdmin><ChannelsPage /></RequireAdmin>} />
        <Route path="/cadastro/agentes" element={<RequireAdmin><AgentsPage /></RequireAdmin>} />
        <Route path="/configuracoes" element={<RequireAdmin><SettingsPage /></RequireAdmin>} />
        <Route path="/cadastro/equipamentos/procurar" element={<RequireAdmin><NetworkScanPage /></RequireAdmin>} />
        <Route path="/configuracoes/usuarios" element={<RequireAdmin><UsersPage /></RequireAdmin>} />
        <Route path="/configuracoes/email" element={<RequireAdmin><EmailSettingsPage /></RequireAdmin>} />
        <Route path="/configuracoes/active-directory" element={<RequireAdmin><DirectoryPage /></RequireAdmin>} />
        <Route path="/configuracoes/sla" element={<RequireAdmin><SlaSettingsPage /></RequireAdmin>} />
        <Route path="/configuracoes/operadoras" element={<RequireAdmin><ProvidersPage /></RequireAdmin>} />
        <Route path="/configuracoes/computadores" element={<RequireAdmin><ComputersPage /></RequireAdmin>} />
        <Route path="/configuracoes/coletor" element={<RequireAdmin><CollectorSettingsPage /></RequireAdmin>} />
        <Route path="/configuracoes/acesso-remoto" element={<RequireAdmin><RemoteSettingsPage /></RequireAdmin>} />
        <Route path="/configuracoes/antenas" element={<RequireAdmin><WifiSettingsPage /></RequireAdmin>} />
        <Route path="/cadastro/equipamentos/:id/atualizacoes" element={<RequireAdmin><DeviceUpdatesPage /></RequireAdmin>} />
        <Route path="/minha-senha" element={<PasswordPage />} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}

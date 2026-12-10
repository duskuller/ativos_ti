import React from 'react';
import ReactDOM from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';
import 'leaflet/dist/leaflet.css';
import './styles/base.css';
import './styles/dashboard.css';
import './styles/admin.css';
import { App } from './App';
import { AuthProvider, useAuth } from './auth';
import { BrandingProvider } from './lib/branding';
import { applyTheme, savedTheme } from './lib/theme';

// Aplica o tema escolhido antes de desenhar a tela (evita piscar claro→escuro).
applyTheme(savedTheme());

function WithBranding({ children }: { children: React.ReactNode }) {
  const { me } = useAuth();
  return <BrandingProvider userKey={me ? `${me.email}|${me.tenantName}` : ''}>{children}</BrandingProvider>;
}

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <BrowserRouter>
      <AuthProvider>
        <WithBranding>
          <App />
        </WithBranding>
      </AuthProvider>
    </BrowserRouter>
  </React.StrictMode>,
);

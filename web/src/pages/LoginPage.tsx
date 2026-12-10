import { useState, type FormEvent } from 'react';
import { Navigate, useNavigate, useSearchParams } from 'react-router-dom';
import { errorMessage } from '../api';
import { useAuth } from '../auth';
import { BrandMark, useBranding } from '../lib/branding';
import { ThemeToggle } from '../components/ThemeToggle';

export function LoginPage() {
  const { me, login } = useAuth();
  const brand = useBranding();
  const [params] = useSearchParams();
  const navigate = useNavigate();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const next = params.get('next') || '/';
  // Só caminhos internos (bloqueia //site.com e /\site.com, que o navegador trata como outro site).
  // Também recusa barra invertida e caracteres de controle em qualquer posição ("/\t/site.com": o navegador
  // remove TAB/quebras de linha e o caminho viraria //site.com).
  const safeNext = /^\/(?![\/\\])[^\\\u0000-\u001f\u007f]*$/.test(next) ? next : '/';
  if (me) return <Navigate to={safeNext} replace />;

  async function submit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await login(email.trim(), password);
      navigate(safeNext, { replace: true });
    } catch (err) {
      const msg = errorMessage(err);
      setError(msg.includes('Sessão') ? 'Usuário ou senha incorretos.' : msg);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="login-page">
      <ThemeToggle floating />
      <form className="login-card" onSubmit={submit}>
        <div className="login-brand">
          <BrandMark size={48} />
          <div>
            <h1>{brand.name || 'Ativos TI'}</h1>
            <p>{brand.name ? 'Ativos TI · monitoramento de filiais e equipamentos' : 'Monitoramento de filiais e equipamentos'}</p>
          </div>
        </div>
        <label className="field">
          <span>E-mail ou usuário</span>
          <input type="text" autoComplete="username" autoCapitalize="none" spellCheck={false} required value={email}
            onChange={(e) => setEmail(e.target.value)} autoFocus aria-describedby="login-user-help" />
          <small className="help" id="login-user-help">Usuário da rede: EMPRESA\joao ou joao@empresa.local</small>
        </label>
        <label className="field">
          <span>Senha</span>
          <input type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
        </label>
        {error && <div className="alert alert-down" role="alert">{error}</div>}
        <button className="btn btn-primary btn-block" disabled={busy}>{busy ? 'Entrando…' : 'Entrar'}</button>
      </form>
      {!brand.hideSourceLink && <a className="source-link source-link-login" href="https://github.com/duskuller/ativos_ti" target="_blank" rel="noopener noreferrer">Ativos TI · software livre (AGPL-3.0) · código-fonte</a>}
    </div>
  );
}

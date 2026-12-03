// Configurações → E-mail: servidor SMTP usado pelos avisos por e-mail.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type ChannelTestResult, type EmailSettingsInput, type SmtpSecurity } from '../api';
import { useAuth } from '../auth';
import { Icon } from '../components/Icon';
import { ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { useAsync } from '../lib/useAsync';

/** Criptografia sugerida pela porta (465 = TLS direto; o resto = STARTTLS). "Sem criptografia" só se escolhido. */
const securityForPort = (port: number): SmtpSecurity => (port === 465 ? 'SslOnConnect' : 'StartTls');

export function EmailSettingsPage() {
  const data = useAsync(() => api.settings.email());
  const { me } = useAuth();
  const [form, setForm] = useState<EmailSettingsInput>({ host: '', port: 587, user: '', password: '', from: '', security: 'StartTls' });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const [to, setTo] = useState('');
  const [testing, setTesting] = useState(false);
  const [test, setTest] = useState<ChannelTestResult | null>(null);

  useEffect(() => {
    const d = data.data;
    if (!d) return;
    setForm({ host: d.host ?? '', port: d.port || 587, user: d.user ?? '', password: '', from: d.from ?? '', security: d.security ?? securityForPort(d.port || 587) });
  }, [data.data]);
  useEffect(() => { if (me?.email && !to) setTo(me.email.includes('@') ? me.email : ''); }, [me, to]);

  const set = <K extends keyof EmailSettingsInput>(k: K, v: EmailSettingsInput[K]) => { setForm((f) => ({ ...f, [k]: v })); setError(null); setSaved(false); };

  function setPort(port: number) {
    // 465 = TLS direto; 587 = STARTTLS. "Sem criptografia" escolhido de propósito não muda sozinho.
    setForm((f) => ({ ...f, port, security: f.security === 'None' ? 'None' : securityForPort(port) }));
    setSaved(false);
  }

  async function save() {
    if (form.host.trim() && !form.from.trim()) return setError('Informe o remetente (ex.: ativos-ti@empresa.com.br).');
    setBusy(true); setError(null);
    try {
      await api.settings.saveEmail({
        host: form.host.trim(), port: Number(form.port) || 587, user: form.user.trim(), from: form.from.trim(),
        security: form.security, password: form.password ? form.password : undefined,
      });
      setSaved(true);
      await data.reload();
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  async function runTest(e: React.FormEvent) {
    e.preventDefault();
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(to.trim())) return setTest({ ok: false, error: 'Informe um e-mail válido para receber o teste.' });
    setTesting(true); setTest(null);
    try {
      setTest(await api.settings.testEmail(to.trim()));
    } catch (ex) {
      setTest({ ok: false, error: errorMessage(ex) });
    } finally {
      setTesting(false);
    }
  }

  const d = data.data;
  return (
    <div className="page narrow">
      <Link to="/configuracoes" className="back-link"><Icon name="arrowLeft" size={14} /> Configurações</Link>
      <PageHeader title="E-mail" subtitle={<>Servidor (SMTP) usado para enviar os avisos por e-mail. Os destinatários ficam em <Link to="/cadastro/avisos">Avisos</Link>.</>} />
      {data.error && <ErrorBox error={data.error} onRetry={data.reload} />}
      {data.loading && !d && <Loading />}
      {d && (
        <>
          {d.usingServerDefault && (
            <div className="alert alert-ok" role="status"><Icon name="info" size={16} />
              <span><b>Usando o servidor configurado na instalação (appsettings).</b> Preencha abaixo só se quiser usar outro.</span></div>
          )}
          {!d.usingServerDefault && !d.host && (
            <div className="alert alert-warn" role="status"><Icon name="alert" size={16} />
              <span><b>Nenhum servidor de e-mail configurado.</b> Os avisos por e-mail não saem até você preencher abaixo.</span></div>
          )}

          <section className="panel">
            <div className="grid-2 grid-host">
              <Field label="Servidor" help="Ex.: smtp.office365.com ou smtp.gmail.com">
                <input value={form.host} onChange={(e) => set('host', e.target.value)} placeholder="smtp.office365.com" spellCheck={false} />
              </Field>
              <Field label="Porta" help="587 (STARTTLS) ou 465">
                <input type="number" min={1} max={65535} value={form.port} onChange={(e) => setPort(Number(e.target.value))} />
              </Field>
            </div>
            <Field label="Criptografia" help="587 = STARTTLS (Microsoft 365, Gmail); 465 = TLS direto.">
              <select value={form.security} onChange={(e) => set('security', e.target.value as SmtpSecurity)}>
                <option value="StartTls">STARTTLS (porta 587) — recomendado</option>
                <option value="SslOnConnect">TLS direto / SSL (porta 465)</option>
                <option value="None">Sem criptografia (não recomendado)</option>
              </select>
            </Field>
            {form.security === 'None' && (
              <div className="alert alert-warn" role="alert"><Icon name="alert" size={16} />
                <span><b>Sem criptografia:</b> o usuário, a senha e os avisos trafegam abertos na rede. Use só com um servidor de
                  e-mail interno que não aceite criptografia (ex.: relay na porta 25).</span></div>
            )}
            <div className="grid-2">
              <Field label="Usuário" help="Normalmente o e-mail da conta que envia.">
                <input value={form.user} onChange={(e) => set('user', e.target.value)} placeholder="ativos-ti@empresa.com.br" autoComplete="off" spellCheck={false} />
              </Field>
              <Field label="Senha" help="Fica guardada no servidor e não aparece de novo.">
                <input type="password" value={form.password ?? ''} onChange={(e) => set('password', e.target.value)} autoComplete="new-password"
                  placeholder={d.hasPassword ? '•••• (mantida — preencha só para trocar)' : ''} />
              </Field>
            </div>
            <Field label="Remetente" help="Endereço que aparece como &quot;De&quot; nos avisos.">
              <input value={form.from} onChange={(e) => set('from', e.target.value)} placeholder="Ativos TI <ativos-ti@empresa.com.br>" spellCheck={false} />
            </Field>

            {error && <div className="alert alert-down" role="alert"><Icon name="alert" size={16} /><span>{error}</span></div>}
            {saved && <div className="alert alert-ok" role="status"><Icon name="checkCircle" size={16} /><span>Configuração salva. Envie um e-mail de teste para conferir.</span></div>}
            <div className="form-actions">
              <button className="btn btn-primary" onClick={save} disabled={busy}>{busy ? 'Salvando…' : 'Salvar'}</button>
            </div>
          </section>

          <section className="panel">
            <h2 className="panel-title"><Icon name="send" size={18} /> Enviar e-mail de teste</h2>
            <p className="muted" style={{ marginTop: -6 }}>Usa a configuração salva. Salve antes de testar.</p>
            <form className="input-row" onSubmit={runTest} noValidate>
              <input type="email" value={to} onChange={(e) => setTo(e.target.value)} placeholder="voce@empresa.com.br" aria-label="Enviar o teste para" />
              <button className="btn btn-secondary" disabled={testing}>
                <Icon name={testing ? 'refresh' : 'send'} size={15} className={testing ? 'spin' : undefined} /> {testing ? 'Enviando…' : 'Enviar e-mail de teste'}
              </button>
            </form>
            {test && (
              <div className={`alert ${test.ok ? 'alert-ok' : 'alert-down'}`} role="status">
                <Icon name={test.ok ? 'checkCircle' : 'alert'} size={16} />
                <span>{test.ok ? `E-mail de teste enviado para ${to.trim()}. Confira a caixa de entrada (e o lixo eletrônico).` : `Não foi possível enviar: ${test.error ?? 'erro desconhecido'}`}</span>
              </div>
            )}
          </section>

          <section className="panel">
            <h2 className="panel-title"><Icon name="info" size={18} /> Dicas</h2>
            <ul className="steps">
              <li><b>Microsoft 365:</b> servidor <span className="mono">smtp.office365.com</span>, porta 587, criptografia STARTTLS. A caixa que envia precisa ter o <b>"SMTP autenticado"</b> habilitado (Centro de administração → Usuários → Email → Gerenciar aplicativos de email).</li>
              <li><b>Gmail / Google Workspace:</b> servidor <span className="mono">smtp.gmail.com</span>, porta 587, criptografia STARTTLS. Use uma <b>senha de app</b> (Conta Google → Segurança → Verificação em duas etapas → Senhas de app), não a senha normal.</li>
              <li>Servidor da própria empresa (Exchange/relay interno): peça à TI o endereço, a porta e se precisa de usuário.</li>
            </ul>
          </section>
        </>
      )}
    </div>
  );
}

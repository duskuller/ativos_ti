// Configurações → Active Directory: entrar no Ativos TI com o usuário e a senha da rede.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type DirectorySettings, type DirectoryTestResult } from '../api';
import { Icon } from '../components/Icon';
import { ErrorBox, Field, Loading, PageHeader, Switch } from '../components/ui';
import { useAsync } from '../lib/useAsync';

const EMPTY: DirectorySettings = {
  enabled: false, host: '', port: 636, useSsl: true, domain: '', netbiosName: '', baseDn: '', adminGroup: '', viewerGroup: '',
};

export function DirectoryPage() {
  const data = useAsync(() => api.directory.get());
  const [form, setForm] = useState<DirectorySettings>(EMPTY);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const [testUser, setTestUser] = useState('');
  const [testPass, setTestPass] = useState('');
  const [testing, setTesting] = useState(false);
  const [test, setTest] = useState<DirectoryTestResult | null>(null);
  const [testError, setTestError] = useState<string | null>(null);

  useEffect(() => {
    if (!data.data) return;
    const d = data.data;
    setForm({
      enabled: d.enabled, host: d.host ?? '', port: d.port || (d.useSsl ? 636 : 389), useSsl: d.useSsl, domain: d.domain ?? '',
      netbiosName: d.netbiosName ?? '', baseDn: d.baseDn ?? '', adminGroup: d.adminGroup ?? '', viewerGroup: d.viewerGroup ?? '',
    });
  }, [data.data]);

  const set = <K extends keyof DirectorySettings>(k: K, v: DirectorySettings[K]) => {
    setForm((f) => ({ ...f, [k]: v })); setError(null); setSaved(false);
  };

  function setSsl(v: boolean) {
    // Troca a porta padrão junto (389 ⇄ 636) se o usuário não tinha mudado.
    setForm((f) => ({ ...f, useSsl: v, port: f.port === (v ? 389 : 636) || !f.port ? (v ? 636 : 389) : f.port }));
    setSaved(false);
  }

  const body = (): DirectorySettings => ({
    ...form,
    host: form.host.trim(), domain: form.domain.trim(),
    netbiosName: form.netbiosName?.trim() || null, baseDn: form.baseDn?.trim() || null,
    adminGroup: form.adminGroup?.trim() || null, viewerGroup: form.viewerGroup?.trim() || null,
    port: Number(form.port) || (form.useSsl ? 636 : 389),
  });

  async function save() {
    if (form.enabled) {
      if (!form.host.trim()) return setError('Informe o servidor do AD (ex.: dc01.empresa.local).');
      if (!form.domain.trim()) return setError('Informe o domínio (ex.: empresa.local).');
      if (!form.adminGroup?.trim()) return setError('Informe o grupo dos administradores.');
    }
    setBusy(true); setError(null);
    try {
      await api.directory.save(body());
      setSaved(true);
      void data.reload();
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  async function runTest(e: React.FormEvent) {
    e.preventDefault();
    if (!testUser.trim() || !testPass) return setTestError('Informe um usuário e a senha do AD para testar.');
    setTesting(true); setTest(null); setTestError(null);
    try {
      setTest(await api.directory.test(body(), testUser.trim(), testPass));
    } catch (ex) {
      setTestError(errorMessage(ex));
    } finally {
      setTesting(false);
    }
  }

  const effectiveBaseDn = data.data?.effectiveBaseDn
    || (form.domain.trim() ? form.domain.trim().split('.').filter(Boolean).map((p) => `DC=${p}`).join(',') : 'DC=empresa,DC=local');

  return (
    <div className="page narrow">
      <Link to="/configuracoes" className="back-link"><Icon name="arrowLeft" size={14} /> Configurações</Link>
      <PageHeader title="Active Directory" subtitle="Entrar no Ativos TI com o usuário e a senha da rede (Windows)." />
      {data.error && <ErrorBox error={data.error} onRetry={data.reload} />}
      {data.loading && !data.data && <Loading />}
      {data.data && (
        <>
          <section className="panel howto-panel">
            <h2 className="panel-title"><Icon name="info" size={18} /> Como funciona</h2>
            <ol className="steps">
              <li>Na tela de entrada, a pessoa digita o usuário da rede (<span className="mono">EMPRESA\joao</span> ou <span className="mono">joao@empresa.local</span>) e a senha do Windows.</li>
              <li>O Ativos TI confere a senha no servidor do AD e lê os grupos da pessoa.</li>
              <li>Quem está no <b>grupo dos administradores</b> entra como Administrador; no <b>grupo de visualização</b>, só vê o painel. Fora dos grupos, não entra.</li>
            </ol>
            <p className="muted small">Os usuários locais (com e-mail e senha do Ativos TI) continuam funcionando.</p>
          </section>

          <section className="panel">
            <div className="switch-row">
              <span><b>Ativar login pelo AD</b><small className="help">Desligado: só usuários locais entram.</small></span>
              <Switch checked={form.enabled} onChange={(v) => set('enabled', v)} label="Ativar login pelo AD" />
            </div>

            <h3 className="section-title">Servidor</h3>
            <div className="grid-2 grid-host">
              <Field label="Servidor (controlador de domínio)" help="Nome ou IP. Ex.: dc01.empresa.local">
                <input value={form.host} onChange={(e) => set('host', e.target.value)} placeholder="dc01.empresa.local" spellCheck={false} />
              </Field>
              <Field label="Porta" help={form.useSsl ? '636 = LDAPS (padrão)' : '389 = LDAP (padrão)'}>
                <input type="number" min={1} max={65535} value={form.port} onChange={(e) => set('port', Number(e.target.value))} />
              </Field>
            </div>
            <label className="check" style={{ paddingTop: 0 }}>
              <input type="checkbox" checked={form.useSsl} onChange={(e) => setSsl(e.target.checked)} />
              <span>Usar LDAPS (conexão criptografada)<small className="help">Recomendado. Precisa de certificado no controlador de domínio.</small></span>
            </label>
            {!form.useSsl && (
              <div className="alert alert-warn" role="alert">
                <Icon name="lock" size={18} />
                <span>
                  <b>A senha dos usuários trafega sem criptografia até o AD. Use LDAPS (636).</b>{' '}
                  Sem LDAPS, qualquer um que capture o tráfego da rede entre o Ativos TI e o controlador de domínio vê as senhas.
                </span>
              </div>
            )}

            <div className="grid-2">
              <Field label="Domínio" help="Ex.: empresa.local">
                <input value={form.domain} onChange={(e) => set('domain', e.target.value)} placeholder="empresa.local" spellCheck={false} />
              </Field>
              <Field label="Nome NetBIOS" help="O que vem antes da barra: EMPRESA\joao">
                <input value={form.netbiosName ?? ''} onChange={(e) => set('netbiosName', e.target.value.toUpperCase())} placeholder="EMPRESA" spellCheck={false} />
              </Field>
            </div>
            <Field label="Base DN (opcional)" help="Onde procurar os usuários. Vazio = o domínio inteiro.">
              <input className="mono" value={form.baseDn ?? ''} onChange={(e) => set('baseDn', e.target.value)} placeholder={effectiveBaseDn} spellCheck={false} />
            </Field>

            <h3 className="section-title">Quem pode entrar</h3>
            <Field label={`Grupo dos administradores${form.enabled ? ' *' : ''}`} help="Nome do grupo (ex.: TI-Admins) ou o DN completo.">
              <input value={form.adminGroup ?? ''} onChange={(e) => set('adminGroup', e.target.value)} placeholder="TI-Admins" spellCheck={false} />
            </Field>
            <Field label="Grupo de visualização (opcional)" help="Vazio = qualquer usuário do domínio entra só para visualizar o painel.">
              <input value={form.viewerGroup ?? ''} onChange={(e) => set('viewerGroup', e.target.value)} placeholder="Ex.: Gerentes-Filiais" spellCheck={false} />
            </Field>

            {error && <div className="alert alert-down" role="alert"><Icon name="alert" size={16} /><span>{error}</span></div>}
            {saved && <div className="alert alert-ok" role="status"><Icon name="checkCircle" size={16} /><span>Configuração salva.</span></div>}
            <div className="form-actions">
              <button className="btn btn-primary" onClick={save} disabled={busy}>{busy ? 'Salvando…' : 'Salvar'}</button>
            </div>
          </section>

          <section className="panel">
            <h2 className="panel-title"><Icon name="activity" size={18} /> Testar conexão</h2>
            <p className="muted" style={{ marginTop: -6 }}>Usa os valores preenchidos acima (mesmo sem salvar). Informe um usuário do AD para conferir a senha e ver os grupos dele. A senha não é guardada.</p>
            <form onSubmit={runTest} noValidate>
              <div className="grid-2">
                <Field label="Usuário do AD"><input value={testUser} onChange={(e) => setTestUser(e.target.value)} placeholder="EMPRESA\joao" autoComplete="off" spellCheck={false} /></Field>
                <Field label="Senha"><input type="password" value={testPass} onChange={(e) => setTestPass(e.target.value)} autoComplete="new-password" /></Field>
              </div>
              <button className="btn btn-secondary" disabled={testing}><Icon name={testing ? 'refresh' : 'activity'} size={15} className={testing ? 'spin' : undefined} /> {testing ? 'Testando…' : 'Testar conexão'}</button>
            </form>
            {testError && <div className="alert alert-down" role="alert"><Icon name="alert" size={16} /><span>{testError}</span></div>}
            {test && (
              <div className={`alert ${test.ok ? 'alert-ok' : 'alert-down'}`} role="status">
                <Icon name={test.ok ? 'checkCircle' : 'alert'} size={16} />
                <span>
                  {test.message}
                  {test.groups && test.groups.length > 0 && (
                    <span className="group-chips">{test.groups.map((g) => <span key={g} className="chip-sm">{g}</span>)}</span>
                  )}
                </span>
              </div>
            )}
          </section>
        </>
      )}
    </div>
  );
}

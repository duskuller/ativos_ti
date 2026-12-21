// Configurações: nome da empresa, o que monitorar e link da TV.
import { useEffect, useState } from 'react';
import { api, errorMessage } from '../api';
import { useAuth } from '../auth';
import { Icon } from '../components/Icon';
import { CopyButton, ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { TV_DONE_KEY, setFlag } from '../components/GettingStarted';
import { MonitoringSection } from '../components/MonitoringSection';
import { LogoUpload } from '../components/LogoUpload';
import { useBranding } from '../lib/branding';
import { Link } from 'react-router-dom';
import { useAsync } from '../lib/useAsync';

export function SettingsPage() {
  const { data, error, loading, reload, setData } = useAsync(() => api.settings.get());
  const { refresh } = useAuth();
  const brand = useBranding();
  const [name, setName] = useState('');
  const [msg, setMsg] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => { if (data) setName(data.tenantName); }, [data]);

  async function saveName() {
    setBusy(true);
    setMsg(null);
    try {
      await api.settings.update(name.trim());
      setMsg('Salvo.');
      void refresh();
      void brand.refresh();
    } catch (e) {
      setMsg(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  async function newLink() {
    if (!confirm('Gerar um novo link da TV? O link atual deixará de funcionar e a TV precisará abrir o novo.')) return;
    try {
      const r = await api.settings.newTvToken();
      setData((d) => (d ? { ...d, tvUrl: r.tvUrl } : d));
    } catch (e) {
      alert(errorMessage(e));
    }
  }

  return (
    <div className="page narrow">
      <PageHeader title="Configurações" />
      {error && <ErrorBox error={error} onRetry={reload} />}
      {loading && !data && <Loading />}
      {data && (
        <>
          <section className="panel">
            <h2 className="panel-title">Empresa</h2>
            <Field label="Nome exibido no painel">
              <div className="input-row">
                <input value={name} onChange={(e) => setName(e.target.value)} />
                <button className="btn btn-primary" onClick={saveName} disabled={busy || !name.trim() || name.trim() === data.tenantName}>Salvar</button>
              </div>
            </Field>
            {msg && <div className="small muted">{msg}</div>}
            <LogoUpload />
          </section>

          <section className="panel settings-links">
            <Link to="/configuracoes/usuarios" className="list-link"><Icon name="users" size={18} /><span><b>Usuários</b><small>Quem entra no Ativos TI e com qual perfil</small></span><Icon name="chevronRight" size={16} /></Link>
            <Link to="/configuracoes/email" className="list-link"><Icon name="mail" size={18} /><span><b>E-mail</b><small>Servidor que envia os avisos por e-mail</small></span><Icon name="chevronRight" size={16} /></Link>
            <Link to="/configuracoes/active-directory" className="list-link"><Icon name="network" size={18} /><span><b>Active Directory</b><small>Entrar com o usuário e a senha da rede</small></span><Icon name="chevronRight" size={16} /></Link>
            <Link to="/configuracoes/sla" className="list-link"><Icon name="clock" size={18} /><span><b>SLA</b><small>Prazos dos incidentes, meta de disponibilidade e relatório mensal</small></span><Icon name="chevronRight" size={16} /></Link>
            <Link to="/configuracoes/operadoras" className="list-link"><Icon name="wifi" size={18} /><span><b>Operadoras</b><small>Operadoras dos links: suporte, contrato e prazo de reparo</small></span><Icon name="chevronRight" size={16} /></Link>
            <Link to="/configuracoes/computadores" className="list-link"><Icon name="server" size={18} /><span><b>Computadores (GPO)</b><small>Uma chave e uma GPO instalam o coletor (SO e atualizações) e o acesso remoto nos PCs</small></span><Icon name="chevronRight" size={16} /></Link>
            <Link to="/configuracoes/coletor" className="list-link"><Icon name="download" size={18} /><span><b>Coletor de atualizações</b><small>Computadores que enviam SO e atualizações pendentes</small></span><Icon name="chevronRight" size={16} /></Link>
            <Link to="/configuracoes/acesso-remoto" className="list-link"><Icon name="lock" size={18} /><span><b>Acesso remoto</b><small>Regras, histórico e computadores com o agente de acesso remoto</small></span><Icon name="chevronRight" size={16} /></Link>
            <Link to="/configuracoes/antenas" className="list-link"><Icon name="wifi" size={18} /><span><b>Antenas (Wi-Fi)</b><small>ExtremeCloud IQ: aparelhos conectados por antena, mapa de calor e horário de pico</small></span><Icon name="chevronRight" size={16} /></Link>
          </section>

          <MonitoringSection />

          <section className="panel">
            <h2 className="panel-title"><Icon name="tv" size={18} /> Link da TV</h2>
            <p className="muted">Mostra o painel em tela cheia, sem menu e sem login. Quem tiver o link consegue ver o painel (somente leitura, não altera nada).</p>
            <div className="input-row" onCopy={() => setFlag(TV_DONE_KEY)}>
              <input className="mono" readOnly value={data.tvUrl} onFocus={(e) => e.target.select()} aria-label="Link da TV" />
              <span onClick={() => setFlag(TV_DONE_KEY)}><CopyButton text={data.tvUrl} label="Copiar link" /></span>
            </div>
            <div className="btn-row">
              <a className="btn btn-secondary" href={data.tvUrl} target="_blank" rel="noreferrer" onClick={() => setFlag(TV_DONE_KEY)}><Icon name="externalLink" size={15} /> Abrir em nova aba</a>
              <button className="btn btn-danger-ghost" onClick={newLink}><Icon name="refresh" size={15} /> Gerar novo link</button>
            </div>
            <p className="muted small">Visão inicial da TV: acrescente ao link <span className="mono">&amp;visao=destaques</span>, <span className="mono">completa</span> ou <span className="mono">mapa</span>. Na tela, o seletor no topo troca a visão.</p>
            <h3 className="section-title">Na TV</h3>
            <ol className="steps">
              <li>Abra o navegador da TV (ou do mini PC ligado a ela) e cole o link. Dica: mande o link para você mesmo por e-mail/Teams e abra lá.</li>
              <li>Aperte <b>F11</b> para tela cheia (o cursor do mouse some sozinho).</li>
              <li>Desative o descanso de tela / economia de energia da TV.</li>
            </ol>
            <p className="muted small">O painel atualiza sozinho em tempo real; se a rede cair, ele reconecta sozinho. Se o link vazar, use <b>Gerar novo link</b>.</p>
          </section>
        </>
      )}
    </div>
  );
}

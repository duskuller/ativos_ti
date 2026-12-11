// Configurações → Computadores (GPO): UMA chave e UM script (instalar-pc.ps1) para o coletor de SO/atualizações
// e o acesso remoto. As telas Coletor e Acesso remoto ficam só com listas, regras e histórico.
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage } from '../api';
import { Icon } from '../components/Icon';
import { ErrorBox, Loading, PageHeader } from '../components/ui';
import { fmtDateTime } from '../lib/format';
import { useAsync } from '../lib/useAsync';

export function ComputersPage() {
  const status = useAsync(() => api.pcs.get());
  const [newKey, setNewKey] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [copied, setCopied] = useState<string | null>(null);

  async function generate() {
    const s = status.data;
    if ((s?.configured || s?.oldKeys) && !confirm('Gerar uma chave nova? A chave anterior deixa de valer: os computadores recebem a nova na próxima vez que ligarem, depois que você atualizar a GPO.')) return;
    setBusy(true); setError(null);
    try { setNewKey((await api.pcs.newKey()).key); setCopied(null); await status.reload(); }
    catch (e) { setError(errorMessage(e)); } finally { setBusy(false); }
  }

  async function copy(id: string, text: string) {
    try { await navigator.clipboard.writeText(text); setCopied(id); } catch { /* sem permissão: o texto está visível */ }
  }

  const s = status.data;
  if (status.error) return <div className="page"><PageHeader title="Computadores (GPO)" /><ErrorBox error={status.error} onRetry={status.reload} /></div>;
  if (!s) return <div className="page"><PageHeader title="Computadores (GPO)" /><Loading /></div>;

  const keyText = newKey ?? 'atp_COLE-A-CHAVE-AQUI';
  const gpo = `-NoProfile -ExecutionPolicy Bypass -File \\\\servidor\\AtivosTI\\computadores\\instalar-pc.ps1 -ServerUrl ${s.serverUrl} -Key ${keyText}`;
  // Unblock-File: arquivos extraidos de zip baixado ficam bloqueados e a politica da empresa (GPO) pode ignorar o -ExecutionPolicy.
  const one = `Get-ChildItem | Unblock-File; powershell -ExecutionPolicy Bypass -File .\\instalar-pc.ps1 -ServerUrl ${s.serverUrl} -Key ${keyText} -ColetarAgora`;

  return (
    <div className="page">
      <PageHeader title="Computadores (GPO)"
        subtitle="Uma chave e uma GPO instalam nos computadores o coletor (colunas SO e Atualizações) e o acesso remoto (botão Conectar)." />
      {error && <ErrorBox error={error} />}

      <div className="updates-kpis">
        <div className="panel kpi-box"><div className="kpi-label">Computadores cadastrados</div><div className="kpi-value">{s.computers}</div><div className="muted small">desktops, notebooks e servidores</div></div>
        <div className="panel kpi-box"><div className="kpi-label">SO e atualizações</div><div className="kpi-value">{s.collecting}</div><div className="muted small">enviaram nas últimas 24 h</div></div>
        <div className="panel kpi-box"><div className="kpi-label">Acesso remoto</div>
          {s.remoteEnabled
            ? <><div className="kpi-value">{s.remoteInstalled}</div><div className="muted small">com agente · <span className="tone-text-ok">{s.remoteOnline} online</span></div></>
            : <><div className="kpi-value muted">—</div><div className="muted small">não instalado no servidor (veja abaixo)</div></>}
        </div>
      </div>

      <div className="panel updates-card">
        <h3 className="section-title">1. Chave dos computadores</h3>
        <p className="help">Uma chave só, para todos os computadores. Ela só permite <b>enviar SO/atualizações</b> e <b>instalar o acesso remoto</b> em computador
          cadastrado — não dá acesso a nenhuma tela.</p>
        {s.oldKeys && !newKey && <div className="alert alert-warn" role="status"><Icon name="alert" size={16} /> <span>Você ainda usa as chaves antigas separadas (coletor/acesso remoto). Elas continuam valendo até você gerar a chave única aqui.</span></div>}
        {s.configured && !newKey && <p>Chave atual: <code>{s.keyPrefix}…</code> criada {s.keyCreatedAt ? fmtDateTime(s.keyCreatedAt) : ''}. Por segurança ela não é mostrada de novo.</p>}
        {newKey && (
          <div className="alert alert-ok" role="status">
            <Icon name="key" size={16} />
            <div className="collector-key">
              <span>Copie agora — ela aparece só esta vez:</span>
              <code>{newKey}</code>
              <button className="btn btn-secondary btn-sm" onClick={() => copy('key', newKey)}><Icon name="copy" size={14} /> {copied === 'key' ? 'Copiada' : 'Copiar'}</button>
            </div>
          </div>
        )}
        <button className="btn btn-primary" onClick={generate} disabled={busy}><Icon name="key" size={15} /> {busy ? 'Gerando…' : s.configured ? 'Trocar chave' : 'Gerar chave'}</button>
      </div>

      <div className="panel updates-card">
        <h3 className="section-title">2. Uma GPO para todos os computadores</h3>
        <ol className="help-list">
          <li>Antes de extrair, <b>desbloqueie o AtivosTI-Agente.zip</b> (botão direito → Propriedades → marque <b>Desbloquear</b> → OK). Depois copie a pasta <b>computadores</b> para um compartilhamento com leitura para <b>Computadores do domínio</b> (ex.: <code>\\servidor\AtivosTI\computadores</code>).</li>
          <li>No <b>Gerenciamento de Política de Grupo</b>, crie uma GPO ligada à OU dos computadores.</li>
          <li>Em <b>Configuração do Computador → Políticas → Configurações do Windows → Scripts → Inicialização</b>, aba <b>Scripts</b>, adicione o script <code>powershell.exe</code> com os parâmetros:
            <pre className="code-block">{gpo}</pre>
            <button className="btn btn-secondary btn-sm" onClick={() => copy('gpo', gpo)}><Icon name="copy" size={14} /> {copied === 'gpo' ? 'Copiado' : 'Copiar parâmetros'}</button>
          </li>
          <li>Ao ligar, cada computador instala (ou atualiza) o <b>coletor</b> e, se o acesso remoto estiver ligado e o computador estiver cadastrado em Equipamentos, o <b>acesso remoto</b>. Nunca trava a inicialização.</li>
        </ol>
        <p><b>Testar em um computador antes</b> (PowerShell como administrador, dentro da pasta <b>computadores</b>):</p>
        <pre className="code-block">{one}</pre>
        <button className="btn btn-secondary btn-sm" onClick={() => copy('one', one)}><Icon name="copy" size={14} /> {copied === 'one' ? 'Copiado' : 'Copiar comando'}</button>
        {!newKey && <p className="muted small">Troque <code>atp_COLE-A-CHAVE-AQUI</code> pela chave (ela só aparece logo depois de gerar). Cole tudo numa linha só.</p>}
        <p className="muted small">Log no computador: <code>C:\ProgramData\AtivosTI\instalar-pc.log</code>. Para remover: <code>desinstalar-pc.ps1</code>.
          Os computadores precisam abrir <b>{s.serverUrl}</b>{s.remoteEnabled ? <> e a porta <b>4430</b> do servidor</> : null}.</p>
      </div>

      {!s.remoteEnabled && (
        <div className="panel updates-card">
          <h3 className="section-title">Acesso remoto: ligar no servidor (uma vez)</h3>
          <p className="help">No servidor do Ativos TI, como administrador, rode o instalador de sempre com a opção <b>-AcessoRemoto</b>
            (dentro da pasta onde você extraiu o AtivosTI-Servidor.zip):</p>
          <pre className="code-block">{'powershell -ExecutionPolicy Bypass -File .\\install-iis.ps1 -AcessoRemoto'}</pre>
          <p className="muted small">Depois disso as próximas atualizações do Ativos TI já atualizam o acesso remoto junto. Não precisa mexer na GPO:
            os computadores instalam o acesso remoto sozinhos na próxima vez que ligarem.</p>
        </div>
      )}

      <p className="muted small">Listas e detalhes: <Link to="/configuracoes/coletor">Coletor de atualizações</Link> · <Link to="/configuracoes/acesso-remoto">Acesso remoto</Link> (regras e histórico).</p>
    </div>
  );
}

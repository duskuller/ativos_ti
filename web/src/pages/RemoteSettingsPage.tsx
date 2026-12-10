// Configurações → Acesso remoto: chave dos PCs (GPO), regras de acesso, histórico e computadores sem cadastro.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type RemoteSettings } from '../api';
import { Icon } from '../components/Icon';
import { EmptyState, ErrorBox, Loading, PageHeader, Switch } from '../components/ui';
import { fmtAgo, fmtDateTime, secondsBetween, fmtDuration } from '../lib/format';
import { REMOTE_RESULT_LABELS } from '../lib/remote';
import { useAsync } from '../lib/useAsync';
import { useNow } from '../lib/useNow';

const RESULT_TONE: Record<string, string> = { Active: 'warn', Requested: 'unknown', Accepted: 'ok', Ended: 'ok', Refused: 'unknown', Failed: 'down' };

export function RemoteSettingsPage() {
  const now = useNow(30_000);
  const status = useAsync(() => api.remote.get());
  const on = status.data?.enabled === true;
  const sessions = useAsync(() => (on ? api.remote.sessions() : Promise.resolve([])), [on]);
  const unlinked = useAsync(() => (on ? api.remote.unlinked() : Promise.resolve([])), [on]);
  const [rules, setRules] = useState<RemoteSettings | null>(null);
  const [newKey, setNewKey] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [msg, setMsg] = useState<{ tone: 'ok' | 'warn' | 'down'; text: string } | null>(null);
  const [copied, setCopied] = useState(false);

  useEffect(() => { if (status.data?.settings) setRules(status.data.settings); }, [status.data]);

  async function generate() {
    if (status.data?.configured && !confirm('Trocar a chave do acesso remoto? Computadores que ainda não instalaram o agente vão precisar da chave nova na GPO. Os já instalados continuam funcionando.')) return;
    setBusy(true); setMsg(null);
    try { setNewKey((await api.remote.newKey()).key); setCopied(false); await status.reload(); }
    catch (e) { setMsg({ tone: 'down', text: errorMessage(e) }); }
    finally { setBusy(false); }
  }

  async function save(next: RemoteSettings) {
    setRules(next); setMsg(null);
    try {
      const r = await api.remote.saveSettings(next);
      setMsg(r.warning ? { tone: 'warn', text: r.warning } : { tone: 'ok', text: 'Regras salvas.' });
    } catch (e) { setMsg({ tone: 'down', text: errorMessage(e) }); await status.reload(); }
  }

  async function copy(text: string) {
    try { await navigator.clipboard.writeText(text); setCopied(true); } catch { /* sem permissão: o texto está visível */ }
  }

  const s = status.data;
  if (status.error) return <div className="page"><PageHeader title="Acesso remoto" /><ErrorBox error={status.error} onRetry={status.reload} /></div>;
  if (!s) return <div className="page"><PageHeader title="Acesso remoto" /><Loading /></div>;

  if (!s.enabled) return (
    <div className="page">
      <PageHeader title="Acesso remoto" subtitle="Conectar na tela dos computadores pelo navegador, com criptografia AES-256." />
      <EmptyState icon="lock" title="O acesso remoto ainda não foi instalado neste servidor">
        <p>No servidor do Ativos TI, rode como administrador o <b>install-meshcentral.ps1</b> (pasta <b>remoto</b> do AtivosTI-Servidor.zip).
          Ele instala o serviço de acesso remoto e liga esta tela. Passo a passo no guia <b>12 · Acesso remoto</b>.</p>
        {s.problem && <p className="muted small">Situação: {s.problem}</p>}
      </EmptyState>
    </div>
  );

  const keyText = newKey ?? 'atr_COLE-A-CHAVE-AQUI';
  const gpo = `-NoProfile -ExecutionPolicy Bypass -File \\\\servidor\\AtivosTI\\remoto\\install-remoto.ps1 -ServerUrl ${s.serverUrl} -Key ${keyText}`;
  const one = `powershell -ExecutionPolicy Bypass -File .\\install-remoto.ps1 -ServerUrl ${s.serverUrl} -Key ${keyText}`;

  return (
    <div className="page">
      <PageHeader title="Acesso remoto" subtitle="Conectar na tela dos computadores pelo navegador, com criptografia AES-256." />
      {s.problem && <div className="alert alert-warn" role="alert"><Icon name="alert" size={16} /> <span>{s.problem} — o botão Conectar volta a funcionar quando o serviço "Ativos TI - Acesso remoto (servidor)" responder.</span></div>}
      {msg && <div className={`alert alert-${msg.tone === 'ok' ? 'ok' : msg.tone === 'warn' ? 'warn' : 'down'}`} role="status">{msg.text}</div>}

      <div className="updates-kpis">
        <div className="panel kpi-box"><div className="kpi-label">Com agente remoto</div><div className="kpi-value">{s.installed}</div><div className="muted small">de {s.computers} computadores cadastrados</div></div>
        <div className="panel kpi-box"><div className="kpi-label">Online agora</div><div className="kpi-value tone-text-ok">{s.online}</div><div className="muted small">prontos para conectar</div></div>
        <div className="panel kpi-box"><div className="kpi-label">Sem cadastro</div><div className={`kpi-value ${s.unlinked > 0 ? 'tone-text-warn' : ''}`}>{s.unlinked}</div><div className="muted small">agente instalado, sem equipamento</div></div>
      </div>

      <div className="panel updates-card">
        <h3 className="section-title">1. Instalar nos computadores (GPO)</h3>
        <p className="help">O instalador <b>pergunta ao Ativos TI</b> se o computador está cadastrado em Equipamentos (pelo IP ou pelo nome).
          Se não estiver, ele não instala nada. Assim, só máquinas cadastradas recebem o agente <b>"Ativos TI - Acesso remoto"</b>.</p>
        {s.configured && !newKey && <p>Chave atual: <code>{s.keyPrefix}…</code> criada {s.keyCreatedAt ? fmtDateTime(s.keyCreatedAt) : ''}. Por segurança ela não é mostrada de novo.</p>}
        {newKey && (
          <div className="alert alert-ok" role="status">
            <Icon name="key" size={16} />
            <div className="collector-key">
              <span>Copie agora — ela aparece só esta vez:</span>
              <code>{newKey}</code>
              <button className="btn btn-secondary btn-sm" onClick={() => copy(newKey)}><Icon name="copy" size={14} /> {copied ? 'Copiada' : 'Copiar'}</button>
            </div>
          </div>
        )}
        <button className="btn btn-primary" onClick={generate} disabled={busy}><Icon name="key" size={15} /> {busy ? 'Gerando…' : s.configured ? 'Trocar chave' : 'Gerar chave'}</button>
        <p style={{ marginTop: 16 }}><b>GPO</b> (Configuração do Computador → Políticas → Configurações do Windows → Scripts → Inicialização, aba <b>Scripts</b>): script <code>powershell.exe</code> com os parâmetros</p>
        <pre className="code-block">{gpo}</pre>
        <p><b>Em um computador</b> (PowerShell como administrador, na pasta <b>remoto</b> do AtivosTI-Agente.zip):</p>
        <pre className="code-block">{one}</pre>
        <p className="muted small">Os computadores e os técnicos precisam abrir <b>{s.meshUrl}</b> (porta do serviço de acesso remoto).</p>
      </div>

      <div className="panel updates-card remote-rules">
        <h3 className="section-title">2. Regras de acesso</h3>
        {rules && <>
          <div className="opt"><Switch checked={rules.promptUser} label="Pedir permissão ao usuário logado" onChange={(v) => save({ ...rules, promptUser: v })} />
            <div className="opt-text"><b>Pedir permissão ao usuário logado</b><div className="muted small">Aviso Permitir/Recusar na tela do usuário (recusa sozinho em 30 s).</div></div></div>
          <div className="opt"><Switch checked disabled label="Faixa vermelha durante o acesso" onChange={() => undefined} />
            <div className="opt-text"><b>Faixa vermelha durante o acesso</b><div className="muted small">Sempre visível no computador acessado, com o nome de quem está acessando.</div></div><span className="opt-fixed">sempre ligada</span></div>
          <div className="opt"><Switch checked={rules.allowFiles} label="Permitir enviar e baixar arquivos" onChange={(v) => save({ ...rules, allowFiles: v })} />
            <div className="opt-text"><b>Permitir enviar/baixar arquivos</b><div className="muted small">Desligado por padrão.</div></div></div>
          <div className="opt"><span style={{ width: 42 }} />
            <div className="opt-text"><b>Conectar direto quando ninguém estiver logado</b> e <b>encerrar sessão parada</b><div className="muted small">Definidos na instalação do servidor (install-meshcentral.ps1). Para mudar, rode o instalador de novo.</div></div></div>
          <div className="opt"><span style={{ width: 42 }} />
            <div className="opt-text"><b>Quem pode conectar</b><div className="muted small">Somente administradores do Ativos TI.</div></div></div>
        </>}
      </div>

      <div className="panel updates-card">
        <h3 className="section-title">3. Histórico de acessos</h3>
        {sessions.error && <ErrorBox error={sessions.error} onRetry={sessions.reload} />}
        {sessions.data && sessions.data.length === 0 && <p className="muted">Nenhum acesso ainda.</p>}
        {sessions.data && sessions.data.length > 0 && (
          <div className="table-wrap"><table className="table cards-sm">
            <thead><tr><th>Quando</th><th>Técnico</th><th>Computador</th><th>Usuário do PC</th><th>Duração</th><th>Resultado</th></tr></thead>
            <tbody>{sessions.data.map((x) => (
              <tr key={x.id}>
                <td data-label="Quando">{fmtDateTime(x.startedAt)}</td>
                <td data-label="Técnico">{x.userName}</td>
                <td data-label="Computador" className="strong">{x.deviceName}</td>
                <td data-label="Usuário do PC">{x.pcUser ?? '—'}</td>
                <td data-label="Duração">{x.result === 'Active' ? 'em andamento' : x.result === 'Ended' && x.endedAt ? fmtDuration(secondsBetween(x.startedAt, x.endedAt, now)) : '—'}</td>
                <td data-label="Resultado"><span className={`badge tone-${RESULT_TONE[x.result] ?? 'unknown'}`}>{REMOTE_RESULT_LABELS[x.result]}</span></td>
              </tr>))}
            </tbody></table></div>
        )}
      </div>

      <div className="panel updates-card">
        <h3 className="section-title">4. Computadores sem cadastro</h3>
        <p className="help">Têm o agente instalado, mas nenhum equipamento tem o mesmo IP ou nome. Cadastre para aparecer o botão Conectar.</p>
        {unlinked.data && unlinked.data.length === 0 && <p className="muted">Nenhum.</p>}
        {unlinked.data && unlinked.data.length > 0 && (
          <div className="table-wrap"><table className="table cards-sm">
            <thead><tr><th>Computador</th><th>IP</th><th>Situação</th><th><span className="sr-only">Ações</span></th></tr></thead>
            <tbody>{unlinked.data.map((n) => (
              <tr key={n.id}>
                <td className="strong">{n.hostname}</td>
                <td data-label="IP" className="mono">{n.ips.join(', ') || '—'}</td>
                <td data-label="Situação">{n.online ? `Online${n.loggedUser ? ' · ' + n.loggedUser : ''}` : `Offline ${fmtAgo(n.lastSeenAt, now)}`}</td>
                <td className="row-actions">
                  <Link className="btn btn-secondary btn-sm" to={`/cadastro/equipamentos?novo=1&nome=${encodeURIComponent(n.hostname)}&ip=${encodeURIComponent(n.ips[0] ?? n.hostname)}`}>
                    <Icon name="plus" size={14} /> Cadastrar</Link>
                </td>
              </tr>))}
            </tbody></table></div>
        )}
      </div>
    </div>
  );
}

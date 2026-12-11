// Configurações → Acesso remoto: regras de acesso, histórico e computadores sem cadastro. Chave/GPO: Configurações → Computadores.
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
  const [msg, setMsg] = useState<{ tone: 'ok' | 'warn' | 'down'; text: string } | null>(null);

  useEffect(() => { if (status.data?.settings) setRules(status.data.settings); }, [status.data]);

  async function save(next: RemoteSettings) {
    setRules(next); setMsg(null);
    try {
      const r = await api.remote.saveSettings(next);
      setMsg(r.warning ? { tone: 'warn', text: r.warning } : { tone: 'ok', text: 'Regras salvas.' });
    } catch (e) { setMsg({ tone: 'down', text: errorMessage(e) }); await status.reload(); }
  }

  const s = status.data;
  if (status.error) return <div className="page"><PageHeader title="Acesso remoto" /><ErrorBox error={status.error} onRetry={status.reload} /></div>;
  if (!s) return <div className="page"><PageHeader title="Acesso remoto" /><Loading /></div>;

  if (!s.enabled) return (
    <div className="page">
      <PageHeader title="Acesso remoto" subtitle="Conectar na tela dos computadores pelo navegador, com criptografia AES-256." />
      <EmptyState icon="lock" title="O acesso remoto ainda não foi instalado neste servidor">
        <p>No servidor do Ativos TI, como administrador, rode o instalador de sempre com a opção <b>-AcessoRemoto</b>:{' '}
          <code>{'powershell -ExecutionPolicy Bypass -File .\\install-iis.ps1 -AcessoRemoto'}</code> (dentro da pasta onde você extraiu o AtivosTI-Servidor.zip).
          Depois, a GPO de <Link to="/configuracoes/computadores">Computadores</Link> instala o agente nos PCs. Passo a passo no guia <b>12 · Acesso remoto</b>.</p>
        {s.problem && <p className="muted small">Situação: {s.problem}</p>}
      </EmptyState>
    </div>
  );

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
        <h3 className="section-title">1. Instalar nos computadores</h3>
        <p className="help">A chave e a GPO ficam em <Link to="/configuracoes/computadores"><b>Configurações → Computadores (GPO)</b></Link>: a mesma GPO instala o coletor e o
          acesso remoto. Só computadores <b>cadastrados em Equipamentos</b> recebem o agente "Ativos TI - Acesso remoto".</p>
        {s.configured && <p className="muted small">Chave em uso: <code>{s.keyPrefix}…</code> criada {s.keyCreatedAt ? fmtDateTime(s.keyCreatedAt) : ''}.</p>}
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

// Agentes coletores (Serviço do Windows que faz ping/SNMP e envia ao servidor).
import { useState } from 'react';
import { api, errorMessage, type AgentCreated } from '../api';
import { Icon } from '../components/Icon';
import { CopyButton, Drawer, EmptyState, ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { fmtAgo, fmtDateTime } from '../lib/format';
import { useAsync } from '../lib/useAsync';
import { useNow } from '../lib/useNow';

export function AgentsPage() {
  const { data, error, loading, reload } = useAsync(() => api.agents.list());
  const [creating, setCreating] = useState(false);
  const [created, setCreated] = useState<AgentCreated | null>(null);
  const now = useNow(15000);

  async function remove(id: string, name: string) {
    if (!confirm(`Excluir o agente "${name}"? Ele deixará de enviar dados.`)) return;
    try { await api.agents.remove(id); await reload(); } catch (e) { alert(errorMessage(e)); }
  }

  return (
    <div className="page">
      <PageHeader
        title="Agentes"
        subtitle="O agente roda como Serviço do Windows na matriz, verifica os equipamentos e envia ao Ativos TI."
        actions={<button className="btn btn-primary" onClick={() => setCreating(true)}><Icon name="plus" size={16} /> Novo agente</button>}
      />
      {error && <ErrorBox error={error} onRetry={reload} />}
      {loading && !data && <Loading />}
      {data && data.length === 0 && (
        <EmptyState
          icon="cpu"
          title="Nenhum agente cadastrado"
          action={<button className="btn btn-primary" onClick={() => setCreating(true)}><Icon name="plus" size={16} /> Gerar chave do agente</button>}
        >
          O agente é um programa que fica num servidor Windows da matriz e testa os equipamentos a cada 5 segundos.
          <b> Sem agente, nada é monitorado.</b> Gere a chave aqui e use-a na instalação.
        </EmptyState>
      )}
      {data && data.some((a) => a.outdated) && (
        <div className="alert alert-warn" role="status">
          <Icon name="alert" size={16} />
          <span>
            <b>{data.filter((a) => a.outdated).length === 1 ? '1 agente está' : `${data.filter((a) => a.outdated).length} agentes estão`} com versão antiga</b>
            {' '}(a deste servidor é {data[0].latestVersion}). Use o <b>AtivosTI-Agente.zip</b> que veio junto com o pacote
            desta versão do servidor: extraia no <b>computador onde o agente está instalado</b> e, no PowerShell como
            administrador, rode <code>powershell -ExecutionPolicy Bypass -File .\install-agent.ps1</code> sem parâmetros
            (mantém o endereço e a chave).
          </span>
        </div>
      )}
      {data && data.length > 0 && (
        <div className="table-wrap">
          <table className="table">
            <thead><tr><th>Estado</th><th>Nome</th><th>Chave</th><th>Último sinal</th><th>Versão</th><th><span className="sr-only">Ações</span></th></tr></thead>
            <tbody>
              {data.map((a) => (
                <tr key={a.id}>
                  <td>
                    <span className={`badge tone-${a.online ? 'ok' : a.lastSeen ? 'down' : 'unknown'}`}>
                      <Icon name={a.online ? 'checkCircle' : a.lastSeen ? 'xCircle' : 'minusCircle'} size={14} />
                      {a.online ? 'Online' : a.lastSeen ? 'Parado' : 'Aguardando instalação'}
                    </span>
                  </td>
                  <td className="strong">{a.name}</td>
                  <td className="mono muted">{a.keyPrefix}…</td>
                  <td title={fmtDateTime(a.lastSeen)}>{a.lastSeen ? fmtAgo(a.lastSeen, now) : '—'}</td>
                  <td className="muted">
                    {a.version ?? '—'}
                    {a.outdated && <span className="badge tone-warn" style={{ marginLeft: 8 }} title={`Versão ${a.latestVersion} disponível`}>Atualizar</span>}
                  </td>
                  <td className="row-actions">
                    <button className="icon-btn danger" title="Excluir" aria-label={`Excluir ${a.name}`} onClick={() => remove(a.id, a.name)}><Icon name="trash" size={16} /></button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {creating && (
        <NewAgent
          onClose={() => setCreating(false)}
          onCreated={(a) => { setCreating(false); setCreated(a); void reload(); }}
        />
      )}
      {created && <AgentKey agent={created} onClose={() => setCreated(null)} />}
    </div>
  );
}

function NewAgent({ onClose, onCreated }: { onClose: () => void; onCreated: (a: AgentCreated) => void }) {
  const [name, setName] = useState('Agente Matriz');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  async function create() {
    if (!name.trim()) return setError('Dê um nome ao agente.');
    setBusy(true);
    setError(null);
    try { onCreated(await api.agents.create(name.trim())); } catch (e) { setError(errorMessage(e)); setBusy(false); }
  }
  return (
    <Drawer title="Novo agente" onClose={onClose} error={error} footer={<>
      <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
      <button className="btn btn-primary" onClick={create} disabled={busy}>{busy ? 'Gerando…' : 'Gerar chave'}</button>
    </>}>
      <Field label="Nome" help="Para você identificar. Ex.: o nome do servidor onde ele será instalado (SRV-MATRIZ).">
        <input value={name} onChange={(e) => setName(e.target.value)} onKeyDown={(e) => { if (e.key === 'Enter') void create(); }} autoFocus />
      </Field>
      <p className="muted small">Ao clicar em <b>Gerar chave</b>, aparece a chave e o comando de instalação, prontos para copiar.</p>
    </Drawer>
  );
}

function AgentKey({ agent, onClose }: { agent: AgentCreated; onClose: () => void }) {
  const serverUrl = window.location.origin;
  const command = `powershell -ExecutionPolicy Bypass -File .\\install-agent.ps1 -ServerUrl ${serverUrl} -Key '${agent.key}'`;
  const config = JSON.stringify({ Agent: { ServerUrl: serverUrl, Key: agent.key } }, null, 2);
  // Esc/clique fora não podem descartar a chave sem querer.
  const close = () => {
    if (confirm('A chave não será exibida de novo. Você já copiou a chave ou o comando de instalação?')) onClose();
  };
  return (
    <Drawer title={`Agente "${agent.name}" criado`} onClose={close} wide footer={<button className="btn btn-primary" onClick={close}>Já copiei, fechar</button>}>
      <div className="alert alert-warn"><Icon name="alert" size={16} /> <span>Copie agora: a chave <b>não será exibida de novo</b>. Se perder, é só excluir este agente e gerar outro.</span></div>

      <h3 className="section-title">Como instalar (5 minutos)</h3>
      <ol className="steps">
        <li>No servidor Windows da <b>matriz</b> (ele precisa alcançar os equipamentos das filiais), extraia o arquivo <b>AtivosTI-Agente.zip</b> numa pasta.</li>
        <li>Abra o <b>PowerShell como Administrador</b> nessa pasta (botão direito no menu Iniciar → <i>Terminal (Admin)</i>, depois <span className="mono">cd</span> até a pasta).</li>
        <li>Cole e execute o comando abaixo:</li>
      </ol>
      <pre className="code">{command}</pre>
      <CopyButton text={command} label="Copiar comando de instalação" />
      <p className="muted small">Em até 30 segundos o agente aparece como <b>Online</b> nesta lista e o painel começa a mostrar os status.</p>

      <details className="details">
        <summary>Prefere configurar à mão? (chave e appsettings.json)</summary>
        <Field label="Chave do agente">
          <div className="input-row">
            <input className="mono" readOnly value={agent.key} onFocus={(e) => e.target.select()} aria-label="Chave do agente" />
            <CopyButton text={agent.key} label="Copiar chave" />
          </div>
        </Field>
        <p className="muted small">Edite o <span className="mono">appsettings.json</span> ao lado do <span className="mono">AtivosTI.Agent.exe</span>:</p>
        <pre className="code">{config}</pre>
        <CopyButton text={config} label="Copiar configuração" />
      </details>
    </Drawer>
  );
}

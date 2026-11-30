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
        subtitle="O agente roda como Serviço do Windows na matriz, verifica os equipamentos e envia ao NetMap."
        actions={<button className="btn btn-primary" onClick={() => setCreating(true)}><Icon name="plus" size={16} /> Novo agente</button>}
      />
      {error && <ErrorBox error={error} onRetry={reload} />}
      {loading && !data && <Loading />}
      {data && data.length === 0 && (
        <EmptyState icon="cpu" title="Nenhum agente cadastrado">Sem agente, nada é monitorado. Clique em <b>Novo agente</b> para gerar a chave de instalação.</EmptyState>
      )}
      {data && data.length > 0 && (
        <div className="table-wrap">
          <table className="table">
            <thead><tr><th>Estado</th><th>Nome</th><th>Chave</th><th>Último sinal</th><th>Versão</th><th /></tr></thead>
            <tbody>
              {data.map((a) => (
                <tr key={a.id}>
                  <td>
                    <span className={`badge tone-${a.online ? 'ok' : a.lastSeen ? 'down' : 'unknown'}`}>
                      <Icon name={a.online ? 'checkCircle' : a.lastSeen ? 'xCircle' : 'minusCircle'} size={14} />
                      {a.online ? 'Online' : a.lastSeen ? 'Parado' : 'Nunca conectou'}
                    </span>
                  </td>
                  <td className="strong">{a.name}</td>
                  <td className="mono muted">{a.keyPrefix}…</td>
                  <td title={fmtDateTime(a.lastSeen)}>{a.lastSeen ? fmtAgo(a.lastSeen, now) : '—'}</td>
                  <td className="muted">{a.version ?? '—'}</td>
                  <td className="row-actions">
                    <button className="icon-btn danger" title="Excluir" onClick={() => remove(a.id, a.name)}><Icon name="trash" size={16} /></button>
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
    try { onCreated(await api.agents.create(name.trim())); } catch (e) { setError(errorMessage(e)); setBusy(false); }
  }
  return (
    <Drawer title="Novo agente" onClose={onClose} footer={<>
      <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
      <button className="btn btn-primary" onClick={create} disabled={busy}>{busy ? 'Gerando…' : 'Gerar chave'}</button>
    </>}>
      <Field label="Nome" help="Ex.: o nome do servidor onde ele será instalado.">
        <input value={name} onChange={(e) => setName(e.target.value)} autoFocus />
      </Field>
      {error && <div className="alert alert-down">{error}</div>}
    </Drawer>
  );
}

function AgentKey({ agent, onClose }: { agent: AgentCreated; onClose: () => void }) {
  const serverUrl = window.location.origin;
  const config = JSON.stringify({ Agent: { ServerUrl: serverUrl, Key: agent.key } }, null, 2);
  return (
    <Drawer title={`Agente "${agent.name}" criado`} onClose={onClose} footer={<button className="btn btn-primary" onClick={onClose}>Já copiei, fechar</button>}>
      <div className="alert alert-warn"><Icon name="alert" size={16} /> Copie a chave agora: ela <b>não será exibida de novo</b>.</div>
      <Field label="Chave do agente">
        <div className="input-row">
          <input className="mono" readOnly value={agent.key} onFocus={(e) => e.target.select()} />
          <CopyButton text={agent.key} />
        </div>
      </Field>
      <h3 className="section-title">Instalação</h3>
      <ol className="steps">
        <li>Copie a pasta do <b>NetMap.Agent</b> para o servidor da matriz (ele precisa alcançar os equipamentos das filiais).</li>
        <li>Edite o <span className="mono">appsettings.json</span> ao lado do <span className="mono">NetMap.Agent.exe</span> com <span className="mono">Agent:ServerUrl</span> e <span className="mono">Agent:Key</span>:</li>
      </ol>
      <pre className="code">{config}</pre>
      <CopyButton text={config} label="Copiar configuração" />
      <p className="muted small">Depois instale/inicie o serviço do Windows. Em até 30 s o agente aparece como <b>Online</b> nesta lista. Veja o passo a passo em docs/instalacao.</p>
    </Drawer>
  );
}

// Canais de aviso: e-mail e Microsoft Teams (Workflows webhook).
import { useState } from 'react';
import { api, errorMessage, type ChannelDto, type ChannelInput, type ChannelType } from '../api';
import { Icon } from '../components/Icon';
import { Check, Drawer, EmptyState, ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { useAsync } from '../lib/useAsync';

export function ChannelsPage() {
  const { data, error, loading, reload } = useAsync(() => api.channels.list());
  const [editing, setEditing] = useState<ChannelDto | 'new' | null>(null);
  const [testing, setTesting] = useState<Record<string, string>>({});

  async function test(c: ChannelDto) {
    setTesting((t) => ({ ...t, [c.id]: 'Enviando…' }));
    try {
      const r = await api.channels.test(c.id);
      setTesting((t) => ({ ...t, [c.id]: r.ok ? '✓ Teste enviado. Confira o destino.' : `Falhou: ${r.error ?? 'erro desconhecido'}` }));
    } catch (e) {
      setTesting((t) => ({ ...t, [c.id]: `Falhou: ${errorMessage(e)}` }));
    }
  }

  async function remove(c: ChannelDto) {
    if (!confirm(`Excluir o canal "${c.name}"?`)) return;
    try { await api.channels.remove(c.id); await reload(); } catch (e) { alert(errorMessage(e)); }
  }

  return (
    <div className="page">
      <PageHeader
        title="Avisos"
        subtitle="Para onde vão os alertas de link fora, equipamento crítico e agente parado (e quando voltam)."
        actions={<button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Novo canal</button>}
      />
      {error && <ErrorBox error={error} onRetry={reload} />}
      {loading && !data && <Loading />}
      {data && data.length === 0 && (
        <EmptyState
          icon="bell"
          title="Nenhum canal de aviso"
          action={<button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Cadastrar e-mail ou Teams</button>}
        >
          Sem canal, os problemas aparecem só no painel. Cadastre um e-mail ou um canal do Microsoft Teams para ser avisado
          quando um <b>link cair</b>, um <b>equipamento crítico</b> parar ou o <b>agente</b> ficar sem sinal — e quando voltarem.
        </EmptyState>
      )}
      {data && data.length > 0 && (
        <div className="card-list">
          {data.map((c) => (
            <div key={c.id} className={`list-card${c.enabled ? '' : ' row-disabled'}`}>
              <div className="list-card-icon"><Icon name={c.type === 'Email' ? 'mail' : 'message'} size={22} /></div>
              <div className="list-card-body">
                <div className="strong">{c.name} {!c.enabled && <span className="tag">INATIVO</span>}</div>
                <div className="muted small ellipsis">{c.type === 'Email' ? c.target : 'Microsoft Teams · webhook configurado'}</div>
                {testing[c.id] && <div role="status" className={`small ${testing[c.id].startsWith('✓') ? 'ok-text' : testing[c.id].startsWith('Falhou') ? 'down-text' : 'muted'}`}>{testing[c.id]}</div>}
              </div>
              <div className="row-actions">
                <button className="btn btn-secondary" onClick={() => test(c)}><Icon name="send" size={15} /> Enviar teste</button>
                <button className="icon-btn" title="Editar" aria-label={`Editar ${c.name}`} onClick={() => setEditing(c)}><Icon name="edit" size={16} /></button>
                <button className="icon-btn danger" title="Excluir" aria-label={`Excluir ${c.name}`} onClick={() => remove(c)}><Icon name="trash" size={16} /></button>
              </div>
            </div>
          ))}
        </div>
      )}
      {editing && (
        <ChannelForm channel={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); void reload(); }} />
      )}
    </div>
  );
}

function ChannelForm({ channel, onClose, onSaved }: { channel: ChannelDto | null; onClose: () => void; onSaved: () => void }) {
  const [form, setForm] = useState<ChannelInput>(() => ({
    type: channel?.type ?? 'Email', name: channel?.name ?? '', target: channel?.target ?? '', enabled: channel?.enabled ?? true,
  }));
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function save() {
    if (!form.name.trim()) return setError('Dê um nome ao canal.');
    if (!form.target.trim()) return setError(form.type === 'Email' ? 'Informe ao menos um destinatário.' : 'Cole a URL do webhook.');
    if (form.type === 'Email') {
      const bad = form.target.split(/[,;]/).map((x) => x.trim()).filter((x) => x && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(x));
      if (bad.length) return setError(`E-mail inválido: ${bad.join(', ')}. Separe vários e-mails por vírgula.`);
    }
    if (form.type === 'Teams' && !/^https:\/\//i.test(form.target.trim())) return setError('A URL do webhook deve começar com https://');
    setSaving(true);
    setError(null);
    const body = { ...form, name: form.name.trim(), target: form.target.trim() };
    try {
      if (channel) await api.channels.update(channel.id, body);
      else await api.channels.create(body);
      onSaved();
    } catch (e) {
      setError(errorMessage(e));
      setSaving(false);
    }
  }

  return (
    <Drawer
      title={channel ? `Editar ${channel.name}` : 'Novo canal de aviso'}
      onClose={onClose}
      error={error}
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
        <button className="btn btn-primary" onClick={save} disabled={saving}>{saving ? 'Salvando…' : 'Salvar'}</button>
      </>}
    >
      <div className="segmented full" role="group" aria-label="Tipo">
        {(['Email', 'Teams'] as ChannelType[]).map((t) => (
          <button key={t} type="button" className={form.type === t ? 'active' : ''} onClick={() => setForm((f) => ({ ...f, type: t }))}>
            <Icon name={t === 'Email' ? 'mail' : 'message'} size={16} /> {t === 'Email' ? 'E-mail' : 'Microsoft Teams'}
          </button>
        ))}
      </div>
      <Field label="Nome">
        <input value={form.name} onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))} placeholder={form.type === 'Email' ? 'Ex.: Equipe de TI' : 'Ex.: Canal NOC no Teams'} />
      </Field>
      {form.type === 'Email' ? (
        <Field label="Destinatários" help="Separe vários e-mails por vírgula. O envio usa o servidor de e-mail (SMTP) configurado na instalação do Ativos TI.">
          <input value={form.target} onChange={(e) => setForm((f) => ({ ...f, target: e.target.value }))} placeholder="ti@empresa.com.br, noc@empresa.com.br" />
        </Field>
      ) : (
        <>
          <Field label="URL do webhook">
            <input className="mono" value={form.target} onChange={(e) => setForm((f) => ({ ...f, target: e.target.value }))} placeholder="https://prod-00.westus.logic.azure.com/workflows/…" />
          </Field>
          <div className="howto">
            <div className="strong"><Icon name="info" size={15} /> Como criar no Teams</div>
            <ol>
              <li>No Teams, abra o canal que vai receber os avisos e clique em <b>⋯ (Mais opções)</b> → <b>Workflows</b>.</li>
              <li>Escolha o modelo <b>"Postar em um canal quando uma solicitação de webhook for recebida"</b>.</li>
              <li>Confirme a equipe e o canal e clique em <b>Adicionar fluxo de trabalho</b>.</li>
              <li><b>Copie a URL</b> exibida no final e cole aqui.</li>
            </ol>
          </div>
        </>
      )}
      <Check label="Ativo" checked={form.enabled} onChange={(v) => setForm((f) => ({ ...f, enabled: v }))} />
      <p className="muted small">Depois de salvar, use <b>Enviar teste</b> para conferir se o aviso chega.</p>
    </Drawer>
  );
}

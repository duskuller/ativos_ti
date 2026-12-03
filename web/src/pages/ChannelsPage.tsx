// Canais de aviso: e-mail, Microsoft Teams (Workflows webhook) e Telegram, cada um com os níveis que recebe.
import { useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type AlertLevel, type ChannelDto, type ChannelInput, type ChannelType } from '../api';
import { Icon, type IconName } from '../components/Icon';
import { Drawer, EmptyState, ErrorBox, Field, Loading, PageHeader, Switch } from '../components/ui';
import { useAsync } from '../lib/useAsync';

export const LEVELS: { key: AlertLevel; label: string; tone: string; help: ReactNode }[] = [
  { key: 'Critical', label: 'Crítico', tone: 'critical', help: 'Link de filial fora, equipamento marcado como crítico fora, monitoramento parado.' },
  { key: 'High', label: 'Alto', tone: 'high', help: 'Qualquer outro equipamento fora (pode gerar mais mensagens).' },
  { key: 'Warning', label: 'Atenção', tone: 'attention', help: 'Impressora sem papel/toner, link lento ou com perda.' },
];

const TYPES: { key: ChannelType; label: string; icon: IconName; sub: string }[] = [
  { key: 'Email', label: 'E-mail', icon: 'mail', sub: 'Uma ou mais caixas' },
  { key: 'Teams', label: 'Teams', icon: 'message', sub: 'Canal do Microsoft Teams' },
  { key: 'Telegram', label: 'Telegram', icon: 'send', sub: 'Grupo ou canal com bot' },
];
const typeInfo = (t: ChannelType) => TYPES.find((x) => x.key === t) ?? TYPES[0];

function toInput(c: ChannelDto): ChannelInput {
  return { type: c.type, name: c.name, target: c.target, enabled: c.enabled, levels: c.levels ?? ['Critical'], notifyRecovery: c.notifyRecovery ?? true };
}

/** Bolinhas coloridas dos níveis (cor + texto). */
export function LevelChips({ levels, recovery }: { levels: AlertLevel[]; recovery?: boolean }) {
  return (
    <span className="level-chips">
      {LEVELS.filter((l) => levels.includes(l.key)).map((l) => (
        <span key={l.key} className="level-chip"><i className={`level-dot ${l.tone}`} aria-hidden />{l.label}</span>
      ))}
      {recovery && <span className="level-chip recovery"><Icon name="checkCircle" size={13} />avisa quando volta</span>}
    </span>
  );
}

export function ChannelsPage() {
  const { data, error, loading, reload, setData } = useAsync(() => api.channels.list());
  const [editing, setEditing] = useState<ChannelDto | 'new' | null>(null);
  const [testing, setTesting] = useState<Record<string, { tone: 'ok' | 'down' | 'muted'; text: string }>>({});
  const [confirmDelete, setConfirmDelete] = useState<string | null>(null);
  const [rowError, setRowError] = useState<{ id: string; msg: string } | null>(null);

  async function test(c: ChannelDto) {
    setTesting((t) => ({ ...t, [c.id]: { tone: 'muted', text: 'Enviando…' } }));
    try {
      const r = await api.channels.test(c.id);
      setTesting((t) => ({ ...t, [c.id]: r.ok ? { tone: 'ok', text: 'Teste enviado. Confira o destino.' } : { tone: 'down', text: `Falhou: ${r.error ?? 'erro desconhecido'}` } }));
    } catch (e) {
      setTesting((t) => ({ ...t, [c.id]: { tone: 'down', text: `Falhou: ${errorMessage(e)}` } }));
    }
  }

  async function toggle(c: ChannelDto, enabled: boolean) {
    setRowError(null);
    setData((list) => list && list.map((x) => (x.id === c.id ? { ...x, enabled } : x)));
    try {
      await api.channels.update(c.id, { ...toInput(c), enabled });
    } catch (e) {
      setData((list) => list && list.map((x) => (x.id === c.id ? { ...x, enabled: c.enabled } : x)));
      setRowError({ id: c.id, msg: errorMessage(e) });
    }
  }

  async function remove(c: ChannelDto) {
    try { await api.channels.remove(c.id); setConfirmDelete(null); await reload(); } catch (e) { setRowError({ id: c.id, msg: errorMessage(e) }); }
  }

  return (
    <div className="page">
      <PageHeader
        title="Avisos"
        subtitle={<>Para onde vão os alertas (e-mail, Teams ou Telegram) e quais níveis cada canal recebe. O e-mail usa o <Link to="/configuracoes/email">servidor de e-mail</Link>.</>}
        actions={<button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Novo canal</button>}
      />
      <div className="level-legend" aria-label="Níveis de aviso">
        {LEVELS.map((l) => <span key={l.key}><i className={`level-dot ${l.tone}`} aria-hidden /><b>{l.label}</b> — {l.help}</span>)}
      </div>
      {error && <ErrorBox error={error} onRetry={reload} />}
      {loading && !data && <Loading />}
      {data && data.length === 0 && (
        <EmptyState
          icon="bell"
          title="Nenhum canal de aviso"
          action={<button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Cadastrar e-mail, Teams ou Telegram</button>}
        >
          Sem canal, os problemas aparecem só no painel. Cadastre um canal para ser avisado quando um <b>link cair</b>,
          um <b>equipamento crítico</b> parar ou o <b>agente</b> ficar sem sinal — e quando voltarem.
        </EmptyState>
      )}
      {data && data.length > 0 && (
        <div className="card-list">
          {data.map((c) => {
            const t = typeInfo(c.type);
            const msg = testing[c.id];
            return (
              <div key={c.id} className={`list-card channel-card${c.enabled ? '' : ' is-off'}`}>
                <div className={`list-card-icon ch-${c.type.toLowerCase()}`}><Icon name={t.icon} size={22} /></div>
                <div className="list-card-body">
                  <div className="strong">{c.name} <span className="muted small">· {t.label}</span>{!c.enabled && <span className="tag">DESLIGADO</span>}</div>
                  <div className="muted small ellipsis">
                    {c.type === 'Email' ? c.target : c.type === 'Teams' ? 'Canal do Teams · webhook configurado' : <>Chat <span className="mono">{c.target}</span>{c.hasSecret ? ' · bot configurado' : ' · falta o token do bot'}</>}
                  </div>
                  <LevelChips levels={c.levels ?? []} recovery={c.notifyRecovery} />
                  {msg && <div role="status" className={`small ${msg.tone === 'ok' ? 'ok-text' : msg.tone === 'down' ? 'down-text' : 'muted'}`}>{msg.text}</div>}
                  {rowError?.id === c.id && <div className="inline-error" role="alert">{rowError.msg}</div>}
                  {confirmDelete === c.id && (
                    <div className="monitor-confirm" role="alert" style={{ marginTop: 6 }}>
                      Excluir o canal "{c.name}"? Ele deixa de receber avisos.
                      <button className="btn btn-danger-ghost btn-sm" onClick={() => remove(c)}>Excluir</button>
                      <button className="btn btn-secondary btn-sm" onClick={() => setConfirmDelete(null)}>Cancelar</button>
                    </div>
                  )}
                </div>
                <div className="row-actions">
                  <Switch checked={c.enabled} label={`Canal ${c.name} ativo`} onChange={(v) => toggle(c, v)} />
                  <button className="btn btn-secondary" onClick={() => test(c)}><Icon name="send" size={15} /> Enviar teste</button>
                  <button className="icon-btn" title="Editar" aria-label={`Editar ${c.name}`} onClick={() => setEditing(c)}><Icon name="edit" size={16} /></button>
                  <button className="icon-btn danger" title="Excluir" aria-label={`Excluir ${c.name}`} onClick={() => { setConfirmDelete(c.id); setRowError(null); }}><Icon name="trash" size={16} /></button>
                </div>
              </div>
            );
          })}
        </div>
      )}
      {editing && (
        <ChannelForm channel={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); void reload(); }} />
      )}
    </div>
  );
}

function ChannelForm({ channel, onClose, onSaved }: { channel: ChannelDto | null; onClose: () => void; onSaved: () => void }) {
  const [form, setForm] = useState<ChannelInput>(() => channel ? toInput(channel) : {
    type: 'Email', name: '', target: '', enabled: true, levels: ['Critical'], notifyRecovery: true,
  });
  const [secret, setSecret] = useState('');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const email = useAsync(() => api.settings.email().catch(() => null));
  const smtpMissing = email.data != null && !email.data.host && !email.data.usingServerDefault;

  const set = <K extends keyof ChannelInput>(k: K, v: ChannelInput[K]) => { setForm((f) => ({ ...f, [k]: v })); setError(null); };
  const toggleLevel = (l: AlertLevel, on: boolean) =>
    set('levels', on ? [...new Set([...form.levels, l])] : form.levels.filter((x) => x !== l));

  async function save() {
    const target = form.target.trim();
    if (!form.name.trim()) return setError('Dê um nome ao canal.');
    if (form.type === 'Email') {
      if (!target) return setError('Informe ao menos um destinatário.');
      const bad = target.split(/[,;]/).map((x) => x.trim()).filter((x) => x && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(x));
      if (bad.length) return setError(`E-mail inválido: ${bad.join(', ')}. Separe vários e-mails por vírgula.`);
    }
    if (form.type === 'Teams') {
      if (!target) return setError('Cole a URL do webhook.');
      if (!/^https:\/\//i.test(target)) return setError('A URL do webhook deve começar com https://');
    }
    if (form.type === 'Telegram') {
      if (!target) return setError('Informe o chat id (ex.: -1001234567890).');
      const keepsSecret = channel?.type === 'Telegram' && channel.hasSecret;
      if (!secret.trim() && !keepsSecret) return setError('Cole o token do bot (do @BotFather).');
    }
    if (form.levels.length === 0) return setError('Escolha pelo menos um nível de aviso.');
    setSaving(true);
    setError(null);
    const body: ChannelInput = { ...form, name: form.name.trim(), target, secret: form.type === 'Telegram' && secret.trim() ? secret.trim() : undefined };
    try {
      if (channel) await api.channels.update(channel.id, body);
      else await api.channels.create(body);
      onSaved();
    } catch (e) {
      setError(errorMessage(e));
      setSaving(false);
    }
  }

  const placeholderName = form.type === 'Email' ? 'Ex.: Equipe de TI' : form.type === 'Teams' ? 'Ex.: Canal NOC no Teams' : 'Ex.: Grupo da TI no Telegram';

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
      <div className="type-picker" role="radiogroup" aria-label="Tipo do canal">
        {TYPES.map((t) => (
          <button key={t.key} type="button" role="radio" aria-checked={form.type === t.key} className={form.type === t.key ? 'active' : ''}
            onClick={() => set('type', t.key)}>
            <span className={`type-icon ch-${t.key.toLowerCase()}`}><Icon name={t.icon} size={20} /></span>
            <b>{t.label}</b>
            <small>{t.sub}</small>
          </button>
        ))}
      </div>

      <Field label="Nome">
        <input value={form.name} onChange={(e) => set('name', e.target.value)} placeholder={placeholderName} />
      </Field>

      {form.type === 'Email' && (
        <>
          <Field label="Destinatários" help="Separe vários e-mails por vírgula (até 20).">
            <input value={form.target} onChange={(e) => set('target', e.target.value)} placeholder="ti@empresa.com.br, noc@empresa.com.br" />
          </Field>
          {smtpMissing ? (
            <div className="alert alert-warn" role="status"><Icon name="alert" size={16} />
              <span><b>Configure o servidor de e-mail.</b> Sem ele os avisos por e-mail não saem. <Link to="/configuracoes/email">Configurações → E-mail</Link></span></div>
          ) : (
            <small className="help block-help"><Icon name="info" size={13} /> O envio usa o servidor de e-mail de <Link to="/configuracoes/email">Configurações → E-mail</Link>.</small>
          )}
        </>
      )}

      {form.type === 'Teams' && (
        <>
          <Field label="URL do webhook">
            <input className="mono" value={form.target} onChange={(e) => set('target', e.target.value)} placeholder="https://prod-00.westus.logic.azure.com/workflows/…" />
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

      {form.type === 'Telegram' && (
        <>
          <div>
            <Field label="Token do bot" help="Fica guardado no servidor e não aparece de novo.">
              <input type="password" className="mono" value={secret} onChange={(e) => { setSecret(e.target.value); setError(null); }} autoComplete="new-password"
                placeholder={channel?.type === 'Telegram' && channel.hasSecret ? '•••• (mantido — preencha só para trocar)' : '123456789:ABC…'} />
            </Field>
            <Field label="Chat id" help="Grupo: começa com -100…  Canal: @nome">
              <input className="mono" value={form.target} onChange={(e) => set('target', e.target.value)} placeholder="-1001234567890" spellCheck={false} />
            </Field>
          </div>
          <div className="howto">
            <div className="strong"><Icon name="info" size={15} /> Como configurar no Telegram</div>
            <ol>
              <li>No Telegram, fale com <b>@BotFather</b> → <span className="mono">/newbot</span> → copie o <b>token</b>.</li>
              <li>Adicione o bot ao <b>grupo da TI</b>.</li>
              <li>Descubra o <b>chat id</b> do grupo (ex.: adicione <b>@RawDataBot</b> ao grupo ou abra <span className="mono">https://api.telegram.org/bot&lt;TOKEN&gt;/getUpdates</span> — começa com <span className="mono">-100…</span>).</li>
              <li>Cole aqui e clique em <b>Enviar teste</b> (na lista, depois de salvar).</li>
            </ol>
          </div>
        </>
      )}

      <h3 className="section-title">O que este canal recebe</h3>
      <div className="checks level-checks">
        {LEVELS.map((l) => (
          <label key={l.key} className="check">
            <input type="checkbox" checked={form.levels.includes(l.key)} onChange={(e) => toggleLevel(l.key, e.target.checked)} />
            <span><span className="level-title"><i className={`level-dot ${l.tone}`} aria-hidden />{l.label}</span><small className="help">{l.help}</small></span>
          </label>
        ))}
        <label className="check check-sep">
          <input type="checkbox" checked={form.notifyRecovery} onChange={(e) => set('notifyRecovery', e.target.checked)} />
          <span>Avisar também quando o problema for resolvido<small className="help">Manda "voltou" para os níveis marcados acima.</small></span>
        </label>
      </div>
      {form.levels.length === 0 && <div className="inline-error" role="alert">Escolha pelo menos um nível de aviso.</div>}

      <label className="check">
        <input type="checkbox" checked={form.enabled} onChange={(e) => set('enabled', e.target.checked)} />
        <span>Ativo<small className="help">Desmarque para pausar os avisos deste canal sem excluí-lo.</small></span>
      </label>
      <p className="muted small">Depois de salvar, use <b>Enviar teste</b> para conferir se o aviso chega. Quedas ao mesmo tempo chegam agrupadas numa só mensagem.</p>
    </Drawer>
  );
}

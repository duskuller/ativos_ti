// Configurações → Usuários: quem entra no Ativos TI, com qual perfil (Administrador / Visualização).
import { useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type UserDto, type UserRole } from '../api';
import { Icon } from '../components/Icon';
import { Drawer, EmptyState, ErrorBox, Field, Loading, PageHeader, Switch } from '../components/ui';
import { fmtDateTime } from '../lib/format';
import { useAsync } from '../lib/useAsync';

const MIN = 10;
const ROLE_LABEL: Record<UserRole, string> = { Admin: 'Administrador', Viewer: 'Visualização' };

export function UsersPage() {
  const users = useAsync(() => api.users.list());
  const [editing, setEditing] = useState<UserDto | 'new' | null>(null);
  const [resetting, setResetting] = useState<UserDto | null>(null);
  const [rowError, setRowError] = useState<{ id: string; msg: string } | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<string | null>(null);

  async function toggleActive(u: UserDto, active: boolean) {
    setRowError(null);
    users.setData((list) => list && list.map((x) => (x.id === u.id ? { ...x, active } : x)));
    try {
      await api.users.update(u.id, { name: u.name, role: u.role, active });
    } catch (e) {
      users.setData((list) => list && list.map((x) => (x.id === u.id ? { ...x, active: u.active } : x)));
      setRowError({ id: u.id, msg: errorMessage(e) });
    }
  }

  async function remove(u: UserDto) {
    setRowError(null);
    try {
      await api.users.remove(u.id);
      setConfirmDelete(null);
      await users.reload();
    } catch (e) {
      setRowError({ id: u.id, msg: errorMessage(e) });
    }
  }

  const list = [...(users.data ?? [])].sort((a, b) => Number(b.isMe) - Number(a.isMe) || a.name.localeCompare(b.name, 'pt-BR'));

  return (
    <div className="page">
      <Link to="/configuracoes" className="back-link"><Icon name="arrowLeft" size={14} /> Configurações</Link>
      <PageHeader
        title="Usuários"
        subtitle={<>Administrador cadastra e altera tudo. Visualização só vê o painel. Usuários da rede (AD) aparecem aqui depois do primeiro acesso — <Link to="/configuracoes/active-directory">configurar o AD</Link>.</>}
        actions={<button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Novo usuário</button>}
      />
      {users.error && <ErrorBox error={users.error} onRetry={users.reload} />}
      {users.loading && !users.data && <Loading />}
      {users.data && users.data.length === 0 && <EmptyState icon="users" title="Nenhum usuário" />}
      {list.length > 0 && (
        <div className="table-wrap">
          <table className="table cards-sm">
            <thead>
              <tr><th>Nome</th><th>E-mail / usuário</th><th>Perfil</th><th>Origem</th><th>Ativo</th><th>Último acesso</th><th><span className="sr-only">Ações</span></th></tr>
            </thead>
            <tbody>
              {list.map((u) => (
                <tr key={u.id} className={u.active ? '' : 'row-disabled'}>
                  <td>
                    <span className="strong">{u.name}</span>
                    {u.isMe && <span className="tag tag-info">VOCÊ</span>}
                    {u.mustChangePassword && u.source === 'Local' && <span className="tag tag-muted" title="Precisa trocar a senha no próximo acesso">troca a senha no 1º acesso</span>}
                    {rowError?.id === u.id && <div className="inline-error" role="alert">{rowError.msg}</div>}
                    {confirmDelete === u.id && (
                      <div className="monitor-confirm" role="alert" style={{ marginTop: 6 }}>
                        Excluir {u.name}? Ele não consegue mais entrar.
                        <button className="btn btn-danger-ghost btn-sm" onClick={() => remove(u)}>Excluir</button>
                        <button className="btn btn-secondary btn-sm" onClick={() => setConfirmDelete(null)}>Cancelar</button>
                      </div>
                    )}
                  </td>
                  <td data-label="Login">{u.email}{u.username && <div className="muted small mono">{u.username}</div>}</td>
                  <td data-label="Perfil"><span className={`role-badge${u.role === 'Admin' ? ' role-admin' : ''}`}>{ROLE_LABEL[u.role]}</span></td>
                  <td data-label="Origem">
                    {u.source === 'Directory'
                      ? <span className="tag tag-info" style={{ marginLeft: 0 }} title="Usuário da rede (Active Directory)">AD</span>
                      : <span className="tag" style={{ marginLeft: 0 }}>LOCAL</span>}
                  </td>
                  <td data-label="Ativo"><Switch checked={u.active} label={`${u.name} ativo`} onChange={(v) => toggleActive(u, v)} /></td>
                  <td data-label="Último acesso" className="muted">{u.lastLoginAt ? fmtDateTime(u.lastLoginAt) : 'nunca'}</td>
                  <td className="row-actions">
                    <button className="icon-btn" title="Editar" aria-label={`Editar ${u.name}`} onClick={() => setEditing(u)}><Icon name="edit" size={16} /></button>
                    {u.source === 'Local' && (
                      <button className="icon-btn" title="Redefinir senha" aria-label={`Redefinir a senha de ${u.name}`} onClick={() => setResetting(u)}><Icon name="key" size={16} /></button>
                    )}
                    {!u.isMe && (
                      <button className="icon-btn danger" title="Excluir" aria-label={`Excluir ${u.name}`} onClick={() => { setConfirmDelete(u.id); setRowError(null); }}><Icon name="trash" size={16} /></button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {editing && <UserForm user={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); void users.reload(); }} />}
      {resetting && <ResetPassword user={resetting} onClose={() => setResetting(null)} onSaved={() => { setResetting(null); void users.reload(); }} />}
    </div>
  );
}

function PasswordRules({ value }: { value: string }) {
  const ok = value.length >= MIN;
  return (
    <ul className="password-rules" aria-live="polite">
      <li className={ok ? 'rule-ok' : 'rule-pending'}><Icon name={ok ? 'checkCircle' : 'minusCircle'} size={16} /><span>Pelo menos {MIN} caracteres, sem repetir sempre o mesmo caractere, sem o e-mail e sem sequências como 123456</span></li>
    </ul>
  );
}

function UserForm({ user, onClose, onSaved }: { user: UserDto | null; onClose: () => void; onSaved: () => void }) {
  const [name, setName] = useState(user?.name ?? '');
  const [email, setEmail] = useState(user?.email ?? '');
  const [role, setRole] = useState<UserRole>(user?.role ?? 'Viewer');
  const [active, setActive] = useState(user?.active ?? true);
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const directory = user?.source === 'Directory';

  async function save() {
    if (!name.trim()) return setError('Informe o nome.');
    if (!user && !email.trim()) return setError('Informe o e-mail.');
    if (!user && password.length < MIN) return setError(`A senha inicial precisa de pelo menos ${MIN} caracteres.`);
    setBusy(true); setError(null);
    try {
      if (user) await api.users.update(user.id, { name: name.trim(), role, active });
      else await api.users.create({ name: name.trim(), email: email.trim(), role, password });
      onSaved();
    } catch (e) {
      setError(errorMessage(e));
      setBusy(false);
    }
  }

  return (
    <Drawer
      title={user ? `Editar ${user.name}` : 'Novo usuário'} onClose={onClose} error={error}
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
        <button className="btn btn-primary" onClick={save} disabled={busy}>{busy ? 'Salvando…' : 'Salvar'}</button>
      </>}
    >
      <Field label="Nome *"><input value={name} onChange={(e) => { setName(e.target.value); setError(null); }} autoFocus placeholder="Ex.: Maria Souza" /></Field>
      <Field label={user ? 'E-mail / usuário' : 'E-mail *'} help={user ? 'O login não pode ser alterado.' : 'É o que a pessoa digita para entrar.'}>
        <input type="email" value={email} onChange={(e) => { setEmail(e.target.value); setError(null); }} disabled={!!user} placeholder="maria@empresa.com.br" autoComplete="off" />
      </Field>
      <Field label="Perfil" help={directory ? 'Usuário da rede: o perfil é recalculado pelos grupos do AD a cada acesso.' : undefined}>
        <div className="segmented full" role="radiogroup" aria-label="Perfil">
          {(['Admin', 'Viewer'] as UserRole[]).map((r) => (
            <button key={r} type="button" role="radio" aria-checked={role === r} className={role === r ? 'active' : ''} onClick={() => setRole(r)}>
              {ROLE_LABEL[r]}
            </button>
          ))}
        </div>
      </Field>
      <RoleHelp role={role} />
      {user ? (
        <label className="check"><input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} />
          <span>Ativo<small className="help">Desmarque para bloquear o acesso sem excluir o usuário.</small></span></label>
      ) : (
        <>
          <Field label="Senha inicial *" help="A pessoa troca a senha no primeiro acesso.">
            <input type="text" value={password} onChange={(e) => { setPassword(e.target.value); setError(null); }} autoComplete="new-password" spellCheck={false} className="mono" />
          </Field>
          <PasswordRules value={password} />
        </>
      )}
    </Drawer>
  );
}

function RoleHelp({ role }: { role: UserRole }): ReactNode {
  return (
    <small className="help block-help">
      <Icon name="info" size={13} /> {role === 'Admin'
        ? 'Administrador: cadastra filiais, equipamentos, avisos, usuários e configurações.'
        : 'Visualização: vê somente o painel (sem cadastros nem configurações).'}
    </small>
  );
}

function ResetPassword({ user, onClose, onSaved }: { user: UserDto; onClose: () => void; onSaved: () => void }) {
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  async function save() {
    if (password.length < MIN) return setError(`A senha precisa de pelo menos ${MIN} caracteres.`);
    setBusy(true); setError(null);
    try {
      await api.users.resetPassword(user.id, password);
      onSaved();
    } catch (e) {
      setError(errorMessage(e));
      setBusy(false);
    }
  }
  return (
    <Drawer
      title={`Redefinir a senha de ${user.name}`} onClose={onClose} error={error}
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
        <button className="btn btn-primary" onClick={save} disabled={busy}>{busy ? 'Salvando…' : 'Redefinir senha'}</button>
      </>}
    >
      <p className="muted" style={{ marginTop: 0 }}>A pessoa vai precisar trocar esta senha no próximo acesso. As sessões abertas dela são encerradas.</p>
      <Field label="Nova senha *">
        <input type="text" value={password} onChange={(e) => { setPassword(e.target.value); setError(null); }} autoFocus autoComplete="new-password" spellCheck={false} className="mono" />
      </Field>
      <PasswordRules value={password} />
    </Drawer>
  );
}

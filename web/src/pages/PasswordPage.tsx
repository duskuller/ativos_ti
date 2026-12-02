// Minha senha: troca da senha do usuário logado (obrigatória no primeiro acesso).
import { useState, type FormEvent, type ReactNode } from 'react';
import { useNavigate } from 'react-router-dom';
import { api, errorMessage } from '../api';
import { useAuth } from '../auth';
import { Icon } from '../components/Icon';
import { Field, PageHeader } from '../components/ui';

const MIN = 10;

export function PasswordPage() {
  const { me, refresh } = useAuth();
  const navigate = useNavigate();
  const forced = !!me?.mustChangePassword;
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [show, setShow] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState(false);

  const longEnough = next.length >= MIN;
  const matches = next.length > 0 && next === confirm;
  const different = next.length > 0 && next !== current;
  const canSubmit = current.length > 0 && longEnough && matches && different && !busy;

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (!canSubmit) return;
    setBusy(true);
    setError(null);
    try {
      await api.auth.changePassword(current, next);
      setDone(true);
      setCurrent(''); setNext(''); setConfirm('');
      await refresh();
      if (forced) navigate('/', { replace: true });
    } catch (err) {
      setError(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }

  const type = show ? 'text' : 'password';

  return (
    <div className="page narrow">
      <PageHeader title="Minha senha" subtitle={me ? <>Conta: <b>{me.email}</b></> : undefined} />

      {forced && (
        <div className="alert alert-warn" role="status">
          <Icon name="lock" size={18} />
          <span>
            <b>Troque a senha inicial para continuar.</b> Ela foi definida na instalação e fica gravada no arquivo de
            configuração do servidor. Depois de trocar, peça para apagar a senha desse arquivo.
          </span>
        </div>
      )}
      {done && !forced && (
        <div className="alert alert-ok" role="status">
          <Icon name="checkCircle" size={18} />
          <span>Senha trocada. Outras sessões abertas com a senha antiga foram encerradas.</span>
        </div>
      )}

      <form className="panel password-form" onSubmit={submit} noValidate>
        <Field label="Senha atual">
          <input type={type} value={current} onChange={(e) => { setCurrent(e.target.value); setError(null); }}
            autoComplete="current-password" autoFocus required />
        </Field>
        <Field label="Nova senha" help="Dica: uma frase curta, fácil de lembrar e difícil de adivinhar (com espaços ou hífens) é mais segura do que uma palavra com símbolos.">
          <input type={type} value={next} onChange={(e) => { setNext(e.target.value); setError(null); }}
            autoComplete="new-password" required minLength={MIN} />
        </Field>
        <Field label="Repita a nova senha">
          <input type={type} value={confirm} onChange={(e) => { setConfirm(e.target.value); setError(null); }}
            autoComplete="new-password" required />
        </Field>

        <label className="check-inline">
          <input type="checkbox" checked={show} onChange={(e) => setShow(e.target.checked)} />
          <Icon name="eye" size={16} /> Mostrar as senhas
        </label>

        <ul className="password-rules" aria-live="polite">
          <Rule ok={longEnough}>Pelo menos {MIN} caracteres</Rule>
          <Rule ok={matches}>As duas senhas novas são iguais</Rule>
          <Rule ok={different}>Diferente da senha atual</Rule>
        </ul>

        {error && (
          <div className="alert alert-down" role="alert">
            <Icon name="alert" size={18} />
            <span>{error}</span>
          </div>
        )}

        <div className="form-actions">
          <button className="btn btn-primary" disabled={!canSubmit}>{busy ? 'Salvando…' : 'Trocar senha'}</button>
        </div>
      </form>
    </div>
  );
}

function Rule({ ok, children }: { ok: boolean; children: ReactNode }) {
  return (
    <li className={ok ? 'rule-ok' : 'rule-pending'}>
      <Icon name={ok ? 'checkCircle' : 'minusCircle'} size={16} />
      <span>{children}</span>
    </li>
  );
}

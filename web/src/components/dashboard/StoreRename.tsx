// Renomear filial direto no painel (só no admin; nunca na TV): lápis → campo → PATCH /api/sites/{id}/name.
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage } from '../../api';
import { Icon } from '../Icon';

const MAX = 60;

interface Ctx {
  enabled: boolean;
  editingId: string | null;
  start: (id: string) => void;
  cancel: () => void;
  /** Salva; devolve a mensagem de erro do servidor ou null. */
  save: (id: string, oldName: string, newName: string) => Promise<string | null>;
  /** Nome que acabou de ser salvo (antes do próximo snapshot chegar). */
  nameOf: (id: string, name: string) => string;
  /** Link para o detalhe da filial (painel do admin). */
  linkTo?: (id: string) => string;
}

const RenameContext = createContext<Ctx>({
  enabled: false, editingId: null, start: () => undefined, cancel: () => undefined,
  save: async () => null, nameOf: (_id, n) => n,
});

export const useRename = () => useContext(RenameContext);

export function RenameProvider({ enabled, linkTo, siteNames, children }: {
  enabled: boolean; linkTo?: (id: string) => string; siteNames: Record<string, string>; children: ReactNode;
}) {
  const [editingId, setEditingId] = useState<string | null>(null);
  const [overrides, setOverrides] = useState<Record<string, string>>({});
  const [toast, setToast] = useState<{ id: string; oldName: string; msg: string } | null>(null);
  const timer = useRef<number>();

  // Quando o snapshot já traz o nome novo, o nome provisório deixa de ser necessário.
  useEffect(() => {
    setOverrides((o) => {
      const next = Object.fromEntries(Object.entries(o).filter(([id, n]) => siteNames[id] !== undefined && siteNames[id] !== n));
      return Object.keys(next).length === Object.keys(o).length ? o : next;
    });
  }, [siteNames]);

  const showToast = useCallback((t: { id: string; oldName: string; msg: string } | null) => {
    window.clearTimeout(timer.current);
    setToast(t);
    if (t) timer.current = window.setTimeout(() => setToast(null), 10_000);
  }, []);
  useEffect(() => () => window.clearTimeout(timer.current), []);

  const save = useCallback(async (id: string, oldName: string, newName: string) => {
    const clean = newName.trim().replace(/\s+/g, ' ');
    if (!clean) return 'Informe um nome';
    if (clean === oldName) { setEditingId(null); return null; }
    try {
      const r = await api.sites.rename(id, clean);
      setOverrides((o) => ({ ...o, [id]: r?.name ?? clean }));
      setEditingId(null);
      showToast({ id, oldName, msg: 'Nome da filial atualizado' });
      return null;
    } catch (e) {
      return errorMessage(e);
    }
  }, [showToast]);

  async function undo() {
    if (!toast) return;
    const { id, oldName } = toast;
    showToast(null);
    try {
      const r = await api.sites.rename(id, oldName);
      setOverrides((o) => ({ ...o, [id]: r?.name ?? oldName }));
      showToast({ id, oldName: '', msg: 'Nome anterior restaurado' });
    } catch (e) {
      showToast({ id, oldName: '', msg: `Não foi possível desfazer: ${errorMessage(e)}` });
    }
  }

  const value = useMemo<Ctx>(() => ({
    enabled, editingId, linkTo,
    start: (id) => setEditingId(id),
    cancel: () => setEditingId(null),
    save,
    nameOf: (id, name) => overrides[id] ?? name,
  }), [enabled, editingId, linkTo, save, overrides]);

  return (
    <RenameContext.Provider value={value}>
      {children}
      <div className="dash-toast" role="status" aria-live="polite" hidden={!toast}>
        {toast && <>
          <span>{toast.msg}</span>
          {toast.oldName && <button type="button" onClick={undo}>Desfazer</button>}
        </>}
      </div>
    </RenameContext.Provider>
  );
}

/** Nome da filial + lápis (admin). Em edição, vira o campo de renomear. */
export function StoreName({ id, name, short, suffix, className, compact }: {
  id: string; name: string; short?: boolean; suffix?: string; className?: string; compact?: boolean;
}) {
  const r = useRename();
  const current = r.nameOf(id, name);
  if (r.enabled && r.editingId === id) return <RenameForm id={id} name={current} />;
  const shown = (short ? current.replace(/^Filial\s+/i, '') || current : current) + (suffix ?? '');
  return (
    <div className={className}>
      {r.linkTo ? <Link className="store-link" to={r.linkTo(id)}>{shown}</Link> : <span>{shown}</span>}
      {r.enabled && (
        <button type="button" className={`rename-btn${compact ? ' compact' : ''}`} aria-label={`Renomear ${current}`} title="Renomear" onClick={() => r.start(id)}>
          <Icon name="pencil" />
        </button>
      )}
    </div>
  );
}

function RenameForm({ id, name }: { id: string; name: string }) {
  const r = useRename();
  const [value, setValue] = useState(name);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const ref = useRef<HTMLInputElement>(null);
  useEffect(() => { ref.current?.focus(); ref.current?.select(); }, []);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    if (busy) return;
    setBusy(true);
    const err = await r.save(id, name, value);
    setBusy(false);
    if (err) { setError(err); ref.current?.focus(); }
  }

  const inputId = `rename-${id}`;
  const errId = `rename-err-${id}`;
  return (
    <form className="rename-form" onSubmit={submit} noValidate onKeyDown={(e) => { if (e.key === 'Escape') { e.stopPropagation(); r.cancel(); } }}>
      <label className="sr-only" htmlFor={inputId}>Nome da filial</label>
      <div className="rename-row">
        <input
          id={inputId} ref={ref} value={value} maxLength={MAX} autoComplete="off"
          onChange={(e) => { setValue(e.target.value); setError(null); }}
          aria-invalid={error ? true : undefined} aria-describedby={error ? errId : undefined}
        />
        <button className="rbtn rbtn-primary" type="submit" disabled={busy}>{busy ? 'Salvando…' : 'Salvar'}</button>
        <button className="rbtn rbtn-plain" type="button" onClick={r.cancel}>Cancelar</button>
      </div>
      <div className="rename-hint">
        {error ? <span className="rename-err" id={errId}>{error}</span> : <span>Enter salva · Esc cancela</span>}
        <span aria-hidden>{value.length}/{MAX}</span>
      </div>
    </form>
  );
}

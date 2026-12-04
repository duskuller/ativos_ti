// Configurações → "O que monitorar": liga/desliga tipos padrão e gerencia os grupos da empresa.
import { useState } from 'react';
import { api, errorMessage, type CategoryToggle, type CustomGroup, type DeviceCategory, type GroupsResponse } from '../api';
import { applyCategoryLabels, CATEGORY_LABELS, DEFAULT_CATEGORY_LABELS } from '../lib/labels';
import { useAsync } from '../lib/useAsync';
import { GroupIcon, Icon } from './Icon';
import { ErrorBox, Loading, Switch } from './ui';

const count = (n: number) => (n === 1 ? '1 equipamento' : `${n} equipamentos`);

function IconPicker({ icons, value, onChange, label }: { icons: string[]; value: string; onChange: (v: string) => void; label: string }) {
  return (
    <div className="icon-picker" role="group" aria-label={label}>
      {icons.map((i) => (
        <button key={i} type="button" aria-pressed={value === i} aria-label={`Ícone ${i}`} title={i} onClick={() => onChange(i)}>
          <GroupIcon icon={i} size={18} />
        </button>
      ))}
    </div>
  );
}

export function MonitoringSection() {
  const { data, error, loading, reload, setData } = useAsync(() => api.groups.get());
  const [err, setErr] = useState<string | null>(null);

  async function toggleCategory(category: DeviceCategory, monitored: boolean) {
    setErr(null);
    setData((d) => d && { ...d, categories: d.categories.map((c) => (c.category === category ? { ...c, monitored } : c)) });
    try {
      await api.groups.setCategory(category, monitored);
    } catch (e) {
      setErr(errorMessage(e));
      void reload();
    }
  }

  return (
    <section className="panel" aria-labelledby="monitor-title">
      <h2 className="panel-title" id="monitor-title"><Icon name="eye" size={18} /> O que monitorar</h2>
      <p className="panel-help">Desmarcado: os equipamentos não são verificados nem aparecem no painel. Eles continuam cadastrados.
        Use o lápis para renomear um tipo. Para incluir um item novo, crie um grupo em <a href="#new-group-name">Grupos da empresa</a>, no fim da lista.</p>
      {error && <ErrorBox error={error} onRetry={reload} />}
      {loading && !data && <Loading />}
      {data && (
        <>
          <ul className="monitor-list" aria-label="Tipos de equipamento">
            {data.categories.map((c) => (
              <CategoryRow key={c.category} cat={c} onToggle={(v) => toggleCategory(c.category, v)}
                onRenamed={(label) => setData((d) => d && { ...d, categories: d.categories.map((x) => (x.category === c.category ? { ...x, label } : x)) })} />
            ))}
          </ul>
          {err && <div className="inline-error" role="alert">{err}</div>}
          <CustomGroups data={data} reload={reload} setData={setData} />
        </>
      )}
    </section>
  );
}

function CategoryRow({ cat, onToggle, onRenamed }: {
  cat: CategoryToggle; onToggle: (v: boolean) => void; onRenamed: (label: string) => void;
}) {
  const defaultLabel = cat.defaultLabel ?? DEFAULT_CATEGORY_LABELS[cat.category];
  const renamed = cat.label !== defaultLabel;
  const [editing, setEditing] = useState(false);
  const [name, setName] = useState(cat.label);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function save(label: string) {
    setBusy(true);
    setError(null);
    try {
      const r = await api.groups.renameCategory(cat.category, label.trim());
      applyCategoryLabels({ ...currentCustom(), [cat.category]: r.label === r.defaultLabel ? undefined : r.label });
      onRenamed(r.label);
      setName(r.label);
      setEditing(false);
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  function cancel() { setEditing(false); setName(cat.label); setError(null); }

  if (editing) {
    return (
      <li className="monitor-row">
        <span className="monitor-icon"><GroupIcon icon={cat.icon} /></span>
        <form className="monitor-edit" onSubmit={(e) => { e.preventDefault(); void save(name); }}
          onKeyDown={(e) => { if (e.key === 'Escape') cancel(); }}>
          <div className="input-row">
            <input value={name} maxLength={40} autoFocus aria-label={`Novo nome para ${defaultLabel}`}
              onChange={(e) => { setName(e.target.value); setError(null); }} aria-invalid={error ? true : undefined} />
            <button className="btn btn-primary" disabled={busy}>Salvar</button>
            <button type="button" className="btn btn-secondary" onClick={cancel}>Cancelar</button>
          </div>
          <span className="help">Nome padrão: {defaultLabel}. Deixe vazio para voltar ao padrão.</span>
          {error && <div className="inline-error" role="alert">{error}</div>}
        </form>
      </li>
    );
  }

  return (
    <li className={`monitor-row${cat.monitored ? '' : ' off'}`}>
      <span className="monitor-icon"><GroupIcon icon={cat.icon} /></span>
      <span className="monitor-body">
        <span className="monitor-label">{cat.label}</span>
        <span className="monitor-count">{count(cat.deviceCount)}{cat.monitored ? '' : ' · não monitorado'}{renamed ? ` · padrão: ${defaultLabel}` : ''}</span>
        {error && <span className="inline-error" role="alert">{error}</span>}
      </span>
      <span className="monitor-actions">
        <button className="icon-btn" aria-label={`Renomear ${cat.label}`} title="Renomear" onClick={() => setEditing(true)}><Icon name="edit" size={16} /></button>
        {renamed && (
          <button className="icon-btn" aria-label={`Voltar ${cat.label} ao nome padrão`} title="Voltar ao nome padrão" disabled={busy}
            onClick={() => void save('')}><Icon name="refresh" size={16} /></button>
        )}
      </span>
      <Switch checked={cat.monitored} label={`Monitorar ${cat.label}`} onChange={onToggle} />
    </li>
  );
}

/** Nomes renomeados que estão valendo agora (para atualizar um sem perder os outros). */
function currentCustom(): Partial<Record<DeviceCategory, string>> {
  const out: Partial<Record<DeviceCategory, string>> = {};
  for (const k of Object.keys(DEFAULT_CATEGORY_LABELS) as DeviceCategory[]) {
    if (CATEGORY_LABELS[k] !== DEFAULT_CATEGORY_LABELS[k]) out[k] = CATEGORY_LABELS[k];
  }
  return out;
}

function CustomGroups({ data, reload, setData }: {
  data: GroupsResponse; reload: () => Promise<void> | void;
  setData: (fn: (d: GroupsResponse | null) => GroupsResponse | null) => void;
}) {
  const icons = data.icons?.length ? data.icons : ['box'];
  const [name, setName] = useState('');
  const [icon, setIcon] = useState(icons[0]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function create(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await api.groups.create({ name: name.trim(), icon, monitored: true });
      setName('');
      await reload();
    } catch (ex) {
      setError(errorMessage(ex));
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <h3 className="subhead">Grupos da empresa</h3>
      <p className="help" style={{ marginBottom: 10 }}>Crie grupos próprios (ex.: Totens, Relógios de ponto) e escolha o grupo no cadastro do equipamento.</p>
      {data.custom.length > 0 ? (
        <ul className="monitor-list" aria-label="Grupos da empresa">
          {data.custom.map((g) => <GroupRow key={g.id} group={g} icons={icons} reload={reload} setData={setData} />)}
        </ul>
      ) : (
        <p className="muted small">Nenhum grupo criado ainda.</p>
      )}
      <form className="new-group" onSubmit={create} noValidate>
        <div className="field">
          <label htmlFor="new-group-name" className="strong small">Novo grupo</label>
          <div className="input-row">
            <input id="new-group-name" value={name} maxLength={40} onChange={(e) => { setName(e.target.value); setError(null); }}
              placeholder="Ex.: Totens de autoatendimento" aria-invalid={error ? true : undefined} aria-describedby={error ? 'new-group-err' : undefined} />
            <button className="btn btn-primary" disabled={busy || !name.trim()}><Icon name="plus" size={16} /> Criar grupo</button>
          </div>
        </div>
        <IconPicker icons={icons} value={icon} onChange={setIcon} label="Ícone do novo grupo" />
        {error && <div className="inline-error" id="new-group-err" role="alert">{error}</div>}
      </form>
    </>
  );
}

function GroupRow({ group, icons, reload, setData }: {
  group: CustomGroup; icons: string[]; reload: () => Promise<void> | void;
  setData: (fn: (d: GroupsResponse | null) => GroupsResponse | null) => void;
}) {
  const [mode, setMode] = useState<'view' | 'edit' | 'delete'>('view');
  const [name, setName] = useState(group.name);
  const [icon, setIcon] = useState(group.icon);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function update(patch: Partial<CustomGroup>) {
    setBusy(true);
    setError(null);
    const next = { name: patch.name ?? group.name, icon: patch.icon ?? group.icon, monitored: patch.monitored ?? group.monitored };
    try {
      await api.groups.update(group.id, next);
      setData((d) => d && { ...d, custom: d.custom.map((c) => (c.id === group.id ? { ...c, ...next } : c)) });
      setMode('view');
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  async function remove() {
    setBusy(true);
    setError(null);
    try {
      await api.groups.remove(group.id);
      await reload();
    } catch (e) {
      setError(errorMessage(e));
      setBusy(false);
    }
  }

  if (mode === 'edit') {
    return (
      <li className="monitor-row">
        <span className="monitor-icon"><GroupIcon icon={icon} /></span>
        <form className="monitor-edit" onSubmit={(e) => { e.preventDefault(); void update({ name: name.trim(), icon }); }}
          onKeyDown={(e) => { if (e.key === 'Escape') { setMode('view'); setName(group.name); setIcon(group.icon); } }}>
          <div className="input-row">
            <input value={name} maxLength={40} autoFocus aria-label="Nome do grupo" onChange={(e) => { setName(e.target.value); setError(null); }}
              aria-invalid={error ? true : undefined} />
            <button className="btn btn-primary" disabled={busy || !name.trim()}>Salvar</button>
            <button type="button" className="btn btn-secondary" onClick={() => { setMode('view'); setName(group.name); setIcon(group.icon); setError(null); }}>Cancelar</button>
          </div>
          <IconPicker icons={icons} value={icon} onChange={setIcon} label={`Ícone do grupo ${group.name}`} />
          {error && <div className="inline-error" role="alert">{error}</div>}
        </form>
      </li>
    );
  }

  return (
    <li className={`monitor-row${group.monitored ? '' : ' off'}`}>
      <span className="monitor-icon"><GroupIcon icon={group.icon} /></span>
      <span className="monitor-body">
        <span className="monitor-label">{group.name}</span>
        {mode === 'delete' ? (
          <span className="monitor-confirm" role="alert">
            Excluir o grupo? {group.deviceCount > 0 ? `Os ${count(group.deviceCount)} voltam para o tipo deles.` : ''}
            <button className="btn btn-danger-ghost btn-sm" onClick={remove} disabled={busy}>Excluir</button>
            <button className="btn btn-secondary btn-sm" onClick={() => setMode('view')}>Cancelar</button>
          </span>
        ) : (
          <span className="monitor-count">{count(group.deviceCount)}{group.monitored ? '' : ' · não monitorado'}</span>
        )}
        {error && <span className="inline-error" role="alert">{error}</span>}
      </span>
      {mode === 'view' && (
        <span className="monitor-actions">
          <button className="icon-btn" aria-label={`Editar ${group.name}`} title="Editar" onClick={() => setMode('edit')}><Icon name="edit" size={16} /></button>
          <button className="icon-btn danger" aria-label={`Excluir ${group.name}`} title="Excluir" onClick={() => setMode('delete')}><Icon name="trash" size={16} /></button>
        </span>
      )}
      <Switch checked={group.monitored} disabled={busy} label={`Monitorar ${group.name}`} onChange={(v) => update({ monitored: v })} />
    </li>
  );
}

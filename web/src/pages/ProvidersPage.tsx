// Configurações → Operadoras: cadastro das operadoras dos links (suporte, contrato e prazo de reparo).
// Os links são marcados no cadastro do equipamento ("Link da filial") e escolhem a operadora daqui.
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type ProviderDto, type ProviderInput } from '../api';
import { Icon } from '../components/Icon';
import { Drawer, EmptyState, ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { fmtHours } from '../lib/labels';
import { useAsync } from '../lib/useAsync';

// Limites iguais aos do servidor (ProviderRules).
const MAX_NAME = 60, MAX_PHONE = 40, MAX_EMAIL = 120, MAX_CONTRACT = 60, MAX_NOTES = 500;
const MIN_HOURS = 0.25, MAX_HOURS = 720;

/** Texto da confirmação de exclusão (a operadora sai; os links ficam sem operadora). */
export function deleteProviderMessage(p: Pick<ProviderDto, 'name' | 'linkCount'>): string {
  if (p.linkCount === 0) return `Excluir a operadora "${p.name}"?`;
  if (p.linkCount === 1) return `Excluir a operadora "${p.name}"? O link fica sem operadora.`;
  return `Excluir a operadora "${p.name}"? Os ${p.linkCount} links ficam sem operadora.`;
}

export function ProvidersPage() {
  const providers = useAsync(() => api.providers.list());
  const [editing, setEditing] = useState<ProviderDto | 'new' | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<string | null>(null);
  const [rowError, setRowError] = useState<{ id: string; msg: string } | null>(null);

  async function remove(p: ProviderDto) {
    setRowError(null);
    try {
      await api.providers.remove(p.id);
      setConfirmDelete(null);
      await providers.reload();
    } catch (e) {
      setRowError({ id: p.id, msg: errorMessage(e) });
    }
  }

  const list = [...(providers.data ?? [])].sort((a, b) => a.name.localeCompare(b.name, 'pt-BR'));

  return (
    <div className="page">
      <Link to="/configuracoes" className="back-link"><Icon name="arrowLeft" size={14} /> Configurações</Link>
      <PageHeader
        title="Operadoras"
        subtitle={<>Operadoras dos links das filiais. Os dados de suporte e o prazo do contrato aparecem no relatório de <Link to="/sla">SLA</Link>. Para ligar um link a uma operadora, marque <b>Link da filial</b> no cadastro do equipamento.</>}
        actions={<button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Nova operadora</button>}
      />
      {providers.error && <ErrorBox error={providers.error} onRetry={providers.reload} />}
      {providers.loading && !providers.data && <Loading />}
      {providers.data && providers.data.length === 0 && (
        <EmptyState
          icon="network"
          title="Nenhuma operadora cadastrada"
          action={<button className="btn btn-primary" onClick={() => setEditing('new')}><Icon name="plus" size={16} /> Cadastrar a primeira operadora</button>}
        >
          Cadastre as operadoras (ex.: Vivo, Claro, Oi) com o telefone do suporte e o contrato. Depois, no cadastro de cada link, escolha a operadora.
        </EmptyState>
      )}
      {list.length > 0 && (
        <div className="table-wrap">
          <table className="table cards-sm">
            <thead>
              <tr><th>Operadora</th><th>Telefone</th><th>E-mail</th><th>Contrato</th><th>Prazo do contrato</th><th className="num">Links</th><th><span className="sr-only">Ações</span></th></tr>
            </thead>
            <tbody>
              {list.map((p) => (
                <tr key={p.id}>
                  <td>
                    <span className="strong">{p.name}</span>
                    {p.notes && <div className="muted small" title={p.notes}>{p.notes.length > 80 ? `${p.notes.slice(0, 80)}…` : p.notes}</div>}
                    {rowError?.id === p.id && <div className="inline-error" role="alert">{rowError.msg}</div>}
                    {confirmDelete === p.id && (
                      <div className="monitor-confirm" role="alert" style={{ marginTop: 6 }}>
                        {deleteProviderMessage(p)}
                        <button className="btn btn-danger-ghost btn-sm" onClick={() => remove(p)}>Excluir</button>
                        <button className="btn btn-secondary btn-sm" onClick={() => setConfirmDelete(null)}>Cancelar</button>
                      </div>
                    )}
                  </td>
                  <td data-label="Telefone">{p.supportPhone ? <a href={`tel:${p.supportPhone.replace(/[^\d+]/g, '')}`}>{p.supportPhone}</a> : <span className="muted">—</span>}</td>
                  <td data-label="E-mail">{p.supportEmail ? <a href={`mailto:${p.supportEmail}`}>{p.supportEmail}</a> : <span className="muted">—</span>}</td>
                  <td data-label="Contrato">{p.contractNumber ?? <span className="muted">—</span>}</td>
                  <td data-label="Prazo do contrato">{p.contractRepairHours != null ? fmtHours(p.contractRepairHours) : <span className="muted" title="Sem prazo no contrato: vale o prazo do SLA">prazo do SLA</span>}</td>
                  <td data-label="Links" className="num">
                    {p.linkCount > 0 ? p.linkCount : <span className="muted">0</span>}
                  </td>
                  <td className="row-actions">
                    <button className="icon-btn" title="Editar" aria-label={`Editar ${p.name}`} onClick={() => setEditing(p)}><Icon name="edit" size={16} /></button>
                    <button className="icon-btn danger" title="Excluir" aria-label={`Excluir ${p.name}`} onClick={() => { setRowError(null); setConfirmDelete(p.id); }}><Icon name="trash" size={16} /></button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {editing && (
        <ProviderForm
          provider={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)}
          onSaved={() => { setEditing(null); void providers.reload(); }}
        />
      )}
    </div>
  );
}

/** "4" / "0,5" / "" → número (ou null se vazio; NaN se inválido). */
function parseHours(v: string): number | null {
  const t = v.trim().replace(',', '.');
  if (!t) return null;
  return /^\d+(\.\d+)?$/.test(t) ? Number(t) : NaN;
}

function ProviderForm({ provider, onClose, onSaved }: { provider: ProviderDto | null; onClose: () => void; onSaved: (p: ProviderDto) => void }) {
  const [form, setForm] = useState(() => ({
    name: provider?.name ?? '',
    supportPhone: provider?.supportPhone ?? '',
    supportEmail: provider?.supportEmail ?? '',
    contractNumber: provider?.contractNumber ?? '',
    hours: provider?.contractRepairHours != null ? String(provider.contractRepairHours).replace('.', ',') : '',
    notes: provider?.notes ?? '',
  }));
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const set = (k: keyof typeof form, v: string) => { setForm((f) => ({ ...f, [k]: v })); setError(null); };

  async function save() {
    const name = form.name.trim();
    if (!name) return setError('Informe o nome da operadora (ex.: Vivo).');
    const email = form.supportEmail.trim();
    if (email && (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email))) return setError('E-mail do suporte inválido');
    const hours = parseHours(form.hours);
    if (hours != null && (Number.isNaN(hours) || hours < MIN_HOURS || hours > MAX_HOURS)) return setError('Prazo do contrato entre 0,25 e 720 horas');
    const body: ProviderInput = {
      name,
      supportPhone: form.supportPhone.trim() || null,
      supportEmail: email || null,
      contractNumber: form.contractNumber.trim() || null,
      contractRepairHours: hours,
      notes: form.notes.trim() || null,
    };
    setSaving(true);
    setError(null);
    try {
      onSaved(provider ? await api.providers.update(provider.id, body) : await api.providers.create(body));
    } catch (e) {
      setError(errorMessage(e));
      setSaving(false);
    }
  }

  return (
    <Drawer
      title={provider ? `Editar ${provider.name}` : 'Nova operadora'}
      onClose={onClose}
      error={error}
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
        <button className="btn btn-primary" onClick={save} disabled={saving}>{saving ? 'Salvando…' : 'Salvar'}</button>
      </>}
    >
      <Field label="Nome da operadora *">
        <input value={form.name} onChange={(e) => set('name', e.target.value)} placeholder="Ex.: Vivo" maxLength={MAX_NAME} autoFocus />
      </Field>
      <div className="grid-2">
        <Field label="Telefone do suporte">
          <input value={form.supportPhone} onChange={(e) => set('supportPhone', e.target.value)} placeholder="Ex.: 0800 770 1515" maxLength={MAX_PHONE} inputMode="tel" />
        </Field>
        <Field label="E-mail do suporte">
          <input value={form.supportEmail} onChange={(e) => set('supportEmail', e.target.value)} placeholder="Ex.: suporte@operadora.com.br" maxLength={MAX_EMAIL} type="email" />
        </Field>
      </div>
      <div className="grid-2">
        <Field label="Número do contrato">
          <input value={form.contractNumber} onChange={(e) => set('contractNumber', e.target.value)} placeholder="Ex.: CT-2024-0098" maxLength={MAX_CONTRACT} />
        </Field>
        <Field label="Prazo de reparo do contrato (horas)" help="Opcional. Vazio = vale o prazo do SLA. Ex.: 4 ou 0,5.">
          <input value={form.hours} onChange={(e) => set('hours', e.target.value)} placeholder="Ex.: 4" inputMode="decimal" />
        </Field>
      </div>
      <Field label="Observações" help={`${form.notes.length}/${MAX_NOTES}`}>
        <textarea value={form.notes} onChange={(e) => set('notes', e.target.value)} rows={3} maxLength={MAX_NOTES} placeholder="Ex.: abrir chamado pelo portal; informar o circuito." />
      </Field>
    </Drawer>
  );
}

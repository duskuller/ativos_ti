// Garantias e licenças: garantia de cada equipamento (data no cadastro do equipamento) e licenças/assinaturas
// com vencimento. Aviso por e-mail/Teams com 60, 30 e 7 dias e no vencimento.
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type LicenseDto, type LicenseInput } from '../api';
import { useAuth } from '../auth';
import { Icon } from '../components/Icon';
import { Drawer, EmptyState, ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { describeExpiry, expiryTone, fmtDateOnly } from '../lib/maintenance';
import { CATEGORY_LABELS } from '../lib/labels';
import { useAsync } from '../lib/useAsync';

function ExpiryBadge({ daysLeft }: { daysLeft: number }) {
  const tone = expiryTone(daysLeft);
  return <span className={`badge tone-${tone}`}>{tone === 'ok' ? 'em dia' : describeExpiry(daysLeft)}</span>;
}

export function WarrantyPage() {
  const { me } = useAuth();
  const isAdmin = me?.role === 'Admin';
  const warranties = useAsync(() => api.warranties());
  const licenses = useAsync(() => api.licenses.list());
  const [editing, setEditing] = useState<LicenseDto | 'new' | null>(null);
  const [confirm, setConfirm] = useState<string | null>(null);
  const [rowError, setRowError] = useState<{ id: string; msg: string } | null>(null);

  async function remove(l: LicenseDto) {
    setRowError(null);
    try {
      await api.licenses.remove(l.id);
      setConfirm(null);
      await licenses.reload();
    } catch (e) {
      setRowError({ id: l.id, msg: errorMessage(e) });
    }
  }

  return (
    <div className="page">
      <PageHeader
        title="Garantias e licenças"
        subtitle={<>O Ativos TI avisa pelos canais de <Link to="/cadastro/avisos">Avisos</Link> (nível Atenção; vencida = Alto) com <b>60, 30 e 7 dias</b> e no dia do vencimento.</>}
      />

      <h2 className="section-title">Garantia dos equipamentos</h2>
      {warranties.error && <ErrorBox error={warranties.error} onRetry={warranties.reload} />}
      {warranties.loading && !warranties.data && <Loading />}
      {warranties.data && warranties.data.length === 0 && (
        <EmptyState icon="shieldCheck" title="Nenhum equipamento com garantia informada">
          Informe o <b>número de série</b> e a <b>garantia até</b> no cadastro do equipamento (<Link to="/cadastro/equipamentos">Equipamentos</Link> → editar → Garantia).
        </EmptyState>
      )}
      {warranties.data && warranties.data.length > 0 && (
        <div className="table-wrap">
          <table className="table cards-sm">
            <thead><tr><th>Equipamento</th><th>Filial</th><th>Tipo</th><th>Nº de série</th><th>Garantia até</th><th>Situação</th></tr></thead>
            <tbody>
              {warranties.data.map((w) => (
                <tr key={w.deviceId}>
                  <td><span className="strong">{w.name}</span><div className="muted small mono">{w.ip}</div></td>
                  <td data-label="Filial">{w.siteName}</td>
                  <td data-label="Tipo">{CATEGORY_LABELS[w.category] ?? w.category}</td>
                  <td data-label="Nº de série" className="mono">{w.serialNumber ?? <span className="muted">—</span>}</td>
                  <td data-label="Garantia até">{fmtDateOnly(w.warrantyUntil)}</td>
                  <td data-label="Situação"><ExpiryBadge daysLeft={w.daysLeft} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <div className="section-head">
        <h2 className="section-title">Licenças e assinaturas</h2>
        {isAdmin && <button className="btn btn-primary btn-sm" onClick={() => setEditing('new')}><Icon name="plus" size={14} /> Nova licença</button>}
      </div>
      {licenses.error && <ErrorBox error={licenses.error} onRetry={licenses.reload} />}
      {licenses.loading && !licenses.data && <Loading />}
      {licenses.data && licenses.data.length === 0 && (
        <EmptyState icon="key" title="Nenhuma licença cadastrada">
          Cadastre antivírus, Microsoft 365, licença do firewall, certificados, domínios… com a data de vencimento.
        </EmptyState>
      )}
      {licenses.data && licenses.data.length > 0 && (
        <div className="table-wrap">
          <table className="table cards-sm">
            <thead><tr><th>Licença</th><th>Fornecedor</th><th className="num">Qtd.</th><th>Vence em</th><th>Situação</th>{isAdmin && <th><span className="sr-only">Ações</span></th>}</tr></thead>
            <tbody>
              {licenses.data.map((l) => (
                <tr key={l.id}>
                  <td>
                    <span className="strong">{l.name}</span>
                    {l.notes && <div className="muted small" title={l.notes}>{l.notes.length > 80 ? `${l.notes.slice(0, 80)}…` : l.notes}</div>}
                    {rowError?.id === l.id && <div className="inline-error" role="alert">{rowError.msg}</div>}
                    {confirm === l.id && (
                      <div className="monitor-confirm" role="alert" style={{ marginTop: 6 }}>
                        Excluir a licença "{l.name}"?
                        <button className="btn btn-danger-ghost btn-sm" onClick={() => remove(l)}>Excluir</button>
                        <button className="btn btn-secondary btn-sm" onClick={() => setConfirm(null)}>Cancelar</button>
                      </div>
                    )}
                  </td>
                  <td data-label="Fornecedor">{l.vendor ?? <span className="muted">—</span>}</td>
                  <td data-label="Qtd." className="num">{l.quantity ?? <span className="muted">—</span>}</td>
                  <td data-label="Vence em">{fmtDateOnly(l.expiresAt)}</td>
                  <td data-label="Situação"><ExpiryBadge daysLeft={l.daysLeft} /></td>
                  {isAdmin && (
                    <td className="row-actions">
                      <button className="icon-btn" title="Editar" aria-label={`Editar ${l.name}`} onClick={() => setEditing(l)}><Icon name="edit" size={16} /></button>
                      <button className="icon-btn danger" title="Excluir" aria-label={`Excluir ${l.name}`} onClick={() => { setRowError(null); setConfirm(l.id); }}><Icon name="trash" size={16} /></button>
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {editing && (
        <LicenseForm license={editing === 'new' ? null : editing} onClose={() => setEditing(null)}
          onSaved={() => { setEditing(null); void licenses.reload(); }} />
      )}
    </div>
  );
}

function LicenseForm({ license, onClose, onSaved }: { license: LicenseDto | null; onClose: () => void; onSaved: () => void }) {
  const [form, setForm] = useState({
    name: license?.name ?? '', vendor: license?.vendor ?? '',
    quantity: license?.quantity != null ? String(license.quantity) : '',
    expiresAt: license?.expiresAt ?? '', notes: license?.notes ?? '',
  });
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const set = (k: keyof typeof form, v: string) => { setForm((f) => ({ ...f, [k]: v })); setError(null); };

  async function save() {
    if (!form.name.trim()) return setError('Informe o nome da licença.');
    if (!form.expiresAt) return setError('Informe a data de vencimento.');
    const qty = form.quantity.trim() ? Number(form.quantity) : null;
    if (qty != null && (!Number.isInteger(qty) || qty < 0)) return setError('Quantidade inválida.');
    const body: LicenseInput = { name: form.name.trim(), vendor: form.vendor.trim() || null, quantity: qty, expiresAt: form.expiresAt, notes: form.notes.trim() || null };
    setSaving(true);
    try {
      if (license) await api.licenses.update(license.id, body);
      else await api.licenses.create(body);
      onSaved();
    } catch (e) {
      setError(errorMessage(e));
      setSaving(false);
    }
  }

  return (
    <Drawer title={license ? `Editar ${license.name}` : 'Nova licença'} onClose={onClose} error={error}
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
        <button className="btn btn-primary" onClick={save} disabled={saving}>{saving ? 'Salvando…' : 'Salvar'}</button>
      </>}>
      <Field label="Nome *"><input value={form.name} onChange={(e) => set('name', e.target.value)} maxLength={120} placeholder="Ex.: Antivírus corporativo" autoFocus /></Field>
      <div className="grid-2">
        <Field label="Fornecedor"><input value={form.vendor} onChange={(e) => set('vendor', e.target.value)} maxLength={80} placeholder="Ex.: Distribuidora X" /></Field>
        <Field label="Quantidade"><input value={form.quantity} onChange={(e) => set('quantity', e.target.value)} inputMode="numeric" placeholder="Ex.: 50" /></Field>
      </div>
      <Field label="Vence em *"><input type="date" value={form.expiresAt} onChange={(e) => set('expiresAt', e.target.value)} /></Field>
      <Field label="Observações" help={`${form.notes.length}/500`}>
        <textarea value={form.notes} onChange={(e) => set('notes', e.target.value)} rows={3} maxLength={500} placeholder="Ex.: renovar pelo portal do fornecedor; chave no cofre de senhas." />
      </Field>
    </Drawer>
  );
}

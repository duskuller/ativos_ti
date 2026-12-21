// Manutenções: janela de manutenção programada por filial ou equipamento. Durante a janela as quedas não geram
// aviso nem incidente de SLA e o painel/TV mostram "Em manutenção". Se continuar fora depois, avisa e abre o SLA.
import { useMemo, useState } from 'react';
import { api, errorMessage, type MaintenanceDto, type MaintenanceState } from '../api';
import { useAuth } from '../auth';
import { Icon } from '../components/Icon';
import { Drawer, EmptyState, ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { fmtDateTime } from '../lib/format';
import { toLocalInput } from '../lib/maintenance';
import { useAsync } from '../lib/useAsync';

const STATE: Record<MaintenanceState, { label: string; tone: string }> = {
  Active: { label: 'Em andamento', tone: 'maint' },
  Scheduled: { label: 'Agendada', tone: 'unknown' },
  Ended: { label: 'Encerrada', tone: 'ok' },
};

export function MaintenancePage() {
  const { me } = useAuth();
  const isAdmin = me?.role === 'Admin';
  const list = useAsync(() => api.maintenance.list());
  const [creating, setCreating] = useState(false);
  const [confirm, setConfirm] = useState<string | null>(null);
  const [rowError, setRowError] = useState<{ id: string; msg: string } | null>(null);

  async function remove(m: MaintenanceDto) {
    setRowError(null);
    try {
      await api.maintenance.remove(m.id);
      setConfirm(null);
      await list.reload();
    } catch (e) {
      setRowError({ id: m.id, msg: errorMessage(e) });
    }
  }

  return (
    <div className="page">
      <PageHeader
        title="Manutenções"
        subtitle={<>Marque uma filial ou um equipamento em <b>manutenção programada</b>: durante o período as quedas não geram aviso nem contam no SLA, e o painel e a TV mostram <b>Em manutenção</b>. Se continuar fora quando o período acabar, o Ativos TI avisa e abre o incidente normalmente.</>}
        actions={isAdmin && <button className="btn btn-primary" onClick={() => setCreating(true)}><Icon name="plus" size={16} /> Nova manutenção</button>}
      />
      {list.error && <ErrorBox error={list.error} onRetry={list.reload} />}
      {list.loading && !list.data && <Loading />}
      {list.data && list.data.length === 0 && (
        <EmptyState icon="wrench" title="Nenhuma manutenção programada"
          action={isAdmin && <button className="btn btn-primary" onClick={() => setCreating(true)}><Icon name="plus" size={16} /> Programar manutenção</button>}>
          Use antes de trocar um switch, mexer no rack ou quando a operadora avisar de uma parada programada.
        </EmptyState>
      )}
      {list.data && list.data.length > 0 && (
        <div className="table-wrap">
          <table className="table cards-sm">
            <thead>
              <tr><th>Situação</th><th>Filial / equipamento</th><th>Início</th><th>Fim</th><th>Motivo</th>{isAdmin && <th><span className="sr-only">Ações</span></th>}</tr>
            </thead>
            <tbody>
              {list.data.map((m) => (
                <tr key={m.id}>
                  <td data-label="Situação"><span className={`badge tone-${STATE[m.state].tone}`}><Icon name="wrench" size={12} /> {STATE[m.state].label}</span></td>
                  <td>
                    <span className="strong">{m.target}</span>
                    <div className="muted small">{m.deviceId ? m.siteName ?? '' : 'Filial inteira'}</div>
                    {rowError?.id === m.id && <div className="inline-error" role="alert">{rowError.msg}</div>}
                    {confirm === m.id && (
                      <div className="monitor-confirm" role="alert" style={{ marginTop: 6 }}>
                        {m.state === 'Active' ? 'Encerrar a manutenção agora? Quem continuar fora passa a gerar aviso.' : 'Excluir esta manutenção da lista?'}
                        <button className="btn btn-danger-ghost btn-sm" onClick={() => remove(m)}>{m.state === 'Active' ? 'Encerrar' : 'Excluir'}</button>
                        <button className="btn btn-secondary btn-sm" onClick={() => setConfirm(null)}>Cancelar</button>
                      </div>
                    )}
                  </td>
                  <td data-label="Início">{fmtDateTime(m.startsAt)}</td>
                  <td data-label="Fim">{fmtDateTime(m.endsAt)}</td>
                  <td data-label="Motivo">{m.reason}{m.createdBy && <div className="muted small">por {m.createdBy}</div>}</td>
                  {isAdmin && (
                    <td className="row-actions">
                      <button className="icon-btn danger" title={m.state === 'Active' ? 'Encerrar agora' : 'Excluir'}
                        aria-label={m.state === 'Active' ? `Encerrar manutenção de ${m.target}` : `Excluir manutenção de ${m.target}`}
                        onClick={() => { setRowError(null); setConfirm(m.id); }}>
                        <Icon name={m.state === 'Active' ? 'octagonX' : 'trash'} size={16} />
                      </button>
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {creating && <MaintenanceForm onClose={() => setCreating(false)} onSaved={() => { setCreating(false); void list.reload(); }} />}
    </div>
  );
}

function MaintenanceForm({ onClose, onSaved }: { onClose: () => void; onSaved: () => void }) {
  const sites = useAsync(() => api.sites.list());
  const devices = useAsync(() => api.devices.list());
  const now = new Date();
  const [form, setForm] = useState({
    kind: 'site' as 'site' | 'device',
    siteId: '', deviceId: '',
    start: toLocalInput(now),
    end: toLocalInput(new Date(now.getTime() + 2 * 3600_000)),
    reason: '',
  });
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const set = (k: keyof typeof form, v: string) => { setForm((f) => ({ ...f, [k]: v })); setError(null); };

  const siteList = useMemo(() => [...(sites.data ?? [])].sort((a, b) => a.name.localeCompare(b.name, 'pt-BR')), [sites.data]);
  const deviceList = useMemo(() => [...(devices.data ?? [])]
    .filter((d) => !form.siteId || d.siteId === form.siteId)
    .sort((a, b) => a.name.localeCompare(b.name, 'pt-BR')), [devices.data, form.siteId]);

  async function save() {
    if (form.kind === 'site' && !form.siteId) return setError('Escolha a filial.');
    if (form.kind === 'device' && !form.deviceId) return setError('Escolha o equipamento.');
    if (!form.start || !form.end) return setError('Informe o início e o fim.');
    const start = new Date(form.start), end = new Date(form.end);
    if (end <= start) return setError('O fim precisa ser depois do início.');
    if (!form.reason.trim()) return setError('Informe o motivo (ex.: troca do switch).');
    setSaving(true);
    try {
      await api.maintenance.create({
        siteId: form.kind === 'site' ? form.siteId : null,
        deviceId: form.kind === 'device' ? form.deviceId : null,
        startsAt: start.toISOString(), endsAt: end.toISOString(), reason: form.reason.trim(),
      });
      onSaved();
    } catch (e) {
      setError(errorMessage(e));
      setSaving(false);
    }
  }

  return (
    <Drawer title="Nova manutenção" onClose={onClose} error={error}
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
        <button className="btn btn-primary" onClick={save} disabled={saving}>{saving ? 'Salvando…' : 'Salvar'}</button>
      </>}>
      <Field label="O que vai entrar em manutenção?">
        <select value={form.kind} onChange={(e) => set('kind', e.target.value)}>
          <option value="site">A filial inteira (todos os equipamentos e links)</option>
          <option value="device">Um equipamento</option>
        </select>
      </Field>
      <Field label={form.kind === 'site' ? 'Filial *' : 'Filial (para filtrar)'}>
        <select value={form.siteId} onChange={(e) => { set('siteId', e.target.value); set('deviceId', ''); }}>
          <option value="">{form.kind === 'site' ? '— Escolha —' : 'Todas'}</option>
          {siteList.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
        </select>
      </Field>
      {form.kind === 'device' && (
        <Field label="Equipamento *">
          <select value={form.deviceId} onChange={(e) => set('deviceId', e.target.value)}>
            <option value="">— Escolha —</option>
            {deviceList.map((d) => <option key={d.id} value={d.id}>{d.name} ({d.ip}){form.siteId ? '' : ` · ${d.siteName}`}</option>)}
          </select>
        </Field>
      )}
      <div className="grid-2">
        <Field label="Início *"><input type="datetime-local" value={form.start} onChange={(e) => set('start', e.target.value)} /></Field>
        <Field label="Fim *" help="No máximo 31 dias."><input type="datetime-local" value={form.end} onChange={(e) => set('end', e.target.value)} /></Field>
      </div>
      <Field label="Motivo *" help={`${form.reason.length}/200`}>
        <input value={form.reason} onChange={(e) => set('reason', e.target.value)} maxLength={200} placeholder="Ex.: troca do switch do 2º andar" />
      </Field>
    </Drawer>
  );
}

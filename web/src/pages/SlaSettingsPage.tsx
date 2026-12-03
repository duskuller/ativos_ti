// Configurações → SLA: prazos por nível, como contar o prazo, meta de disponibilidade, relatório mensal e quadro na TV.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type ChannelTestResult, type SlaSettings } from '../api';
import { Icon } from '../components/Icon';
import { ErrorBox, Field, Loading, PageHeader, Switch } from '../components/ui';
import { DEFAULT_ON_TIME_TARGET, fmtDay, fmtMinutes, fmtPct, periodLabel, periodRange } from '../lib/sla';
import { useAsync } from '../lib/useAsync';
import '../styles/sla.css';

/** Fusos comuns no Brasil (IANA). Um valor diferente já gravado continua aparecendo na lista. */
const ZONES: { id: string; label: string }[] = [
  { id: 'America/Sao_Paulo', label: 'Brasília / São Paulo (UTC−3)' },
  { id: 'America/Fortaleza', label: 'Fortaleza (UTC−3)' },
  { id: 'America/Recife', label: 'Recife (UTC−3)' },
  { id: 'America/Bahia', label: 'Salvador / Bahia (UTC−3)' },
  { id: 'America/Belem', label: 'Belém (UTC−3)' },
  { id: 'America/Manaus', label: 'Manaus (UTC−4)' },
  { id: 'America/Cuiaba', label: 'Cuiabá (UTC−4)' },
  { id: 'America/Porto_Velho', label: 'Porto Velho (UTC−4)' },
  { id: 'America/Rio_Branco', label: 'Rio Branco (UTC−5)' },
  { id: 'America/Noronha', label: 'Fernando de Noronha (UTC−2)' },
];

/** Seg..Dom (valor = DayOfWeek: 0 domingo). */
const DAYS: { v: number; label: string }[] = [
  { v: 1, label: 'Seg' }, { v: 2, label: 'Ter' }, { v: 3, label: 'Qua' }, { v: 4, label: 'Qui' },
  { v: 5, label: 'Sex' }, { v: 6, label: 'Sáb' }, { v: 0, label: 'Dom' },
];

type SendPeriod = 'mes-passado' | 'mes' | '90d';
const SEND_PERIODS: { key: SendPeriod; label: string }[] = [
  { key: 'mes-passado', label: 'Mês passado' },
  { key: 'mes', label: 'Este mês (até hoje)' },
  { key: '90d', label: 'Últimos 90 dias' },
];

interface Form {
  critical: string; high: string; warning: string;
  businessHoursOnly: boolean; businessStart: string; businessEnd: string; businessDays: number[];
  timeZoneId: string; availability: string; onTime: string; reportEnabled: boolean; reportRecipients: string; showOnTv: boolean;
}

/** Minutos → horas para o campo ("240" → "4", "30" → "0,5"). */
const toHours = (min: number) => (Math.round((min / 60) * 100) / 100).toLocaleString('pt-BR', { maximumFractionDigits: 2 });
/** Número digitado com vírgula ou ponto. */
const parseNum = (s: string) => (s.trim() === '' ? NaN : Number(s.trim().replace(/\./g, s.includes(',') ? '' : '.').replace(',', '.')));

function fromDto(d: SlaSettings): Form {
  return {
    critical: toHours(d.criticalMinutes), high: toHours(d.highMinutes), warning: toHours(d.warningMinutes),
    businessHoursOnly: d.businessHoursOnly, businessStart: d.businessStart, businessEnd: d.businessEnd,
    businessDays: d.businessDays ?? [], timeZoneId: d.timeZoneId,
    availability: d.availabilityTargetPercent.toLocaleString('pt-BR', { maximumFractionDigits: 3 }),
    onTime: (d.onTimeTargetPercent ?? DEFAULT_ON_TIME_TARGET).toLocaleString('pt-BR', { maximumFractionDigits: 1 }),
    reportEnabled: d.reportEnabled, reportRecipients: d.reportRecipients ?? '', showOnTv: d.showOnTv,
  };
}

export function SlaSettingsPage() {
  const data = useAsync(() => api.sla.settings());
  const [form, setForm] = useState<Form | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const [dirty, setDirty] = useState(false);
  const [sendPeriod, setSendPeriod] = useState<SendPeriod>('mes-passado');
  const [sending, setSending] = useState(false);
  const [sent, setSent] = useState<(ChannelTestResult & { label: string }) | null>(null);

  useEffect(() => { if (data.data) setForm(fromDto(data.data)); }, [data.data]);

  const set = <K extends keyof Form>(k: K, v: Form[K]) => {
    setForm((f) => (f ? { ...f, [k]: v } : f));
    setError(null); setSaved(false); setDirty(true);
  };
  const toggleDay = (v: number) => form && set('businessDays', form.businessDays.includes(v) ? form.businessDays.filter((d) => d !== v) : [...form.businessDays, v]);

  function build(f: Form): SlaSettings | string {
    const mins: number[] = [];
    for (const [label, value] of [['Crítico', f.critical], ['Alto', f.high], ['Atenção', f.warning]] as const) {
      const h = parseNum(value);
      const m = Math.round(h * 60);
      if (!Number.isFinite(h) || m < 1 || m > 43200) return `Prazo do nível ${label}: informe em horas, de 0,1 a 720 (ex.: 4 ou 0,5).`;
      mins.push(m);
    }
    if (f.businessHoursOnly) {
      if (!/^\d{2}:\d{2}$/.test(f.businessStart) || !/^\d{2}:\d{2}$/.test(f.businessEnd)) return 'Informe o início e o fim do horário comercial.';
      if (f.businessEnd <= f.businessStart) return 'Horário comercial: o fim deve ser depois do início.';
    }
    if (f.businessDays.length === 0) return 'Escolha pelo menos um dia de atendimento.';
    const avail = parseNum(f.availability);
    if (!Number.isFinite(avail) || avail < 90 || avail > 100) return 'Meta de disponibilidade: informe de 90 a 100 (ex.: 99,5).';
    const onTime = parseNum(f.onTime);
    if (!Number.isFinite(onTime) || onTime < 50 || onTime > 100) return 'Meta de % no prazo: informe de 50 a 100 (ex.: 90).';
    if (f.reportEnabled && !f.reportRecipients.trim()) return 'Informe pelo menos um destinatário para o relatório mensal.';
    return {
      criticalMinutes: mins[0], highMinutes: mins[1], warningMinutes: mins[2],
      businessHoursOnly: f.businessHoursOnly, businessStart: f.businessStart || '08:00', businessEnd: f.businessEnd || '18:00',
      businessDays: [...f.businessDays].sort((a, b) => a - b), timeZoneId: f.timeZoneId, availabilityTargetPercent: avail,
      onTimeTargetPercent: onTime,
      reportEnabled: f.reportEnabled, reportRecipients: f.reportRecipients.trim() || null, showOnTv: f.showOnTv,
    };
  }

  async function save() {
    if (!form) return;
    const body = build(form);
    if (typeof body === 'string') { setError(body); return; }
    setBusy(true); setError(null);
    try {
      const r = await api.sla.saveSettings(body);
      data.setData(r);
      setSaved(true); setDirty(false);
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  async function sendNow() {
    const { from, to } = periodRange(sendPeriod);
    const label = periodLabel(from, to);
    setSending(true); setSent(null);
    try {
      setSent({ ...(await api.sla.send(from, to)), label });
    } catch (e) {
      setSent({ ok: false, error: errorMessage(e), label });
    } finally {
      setSending(false);
    }
  }

  const d = data.data;
  const availNum = form ? parseNum(form.availability) : NaN;
  const onTimeNum = form ? parseNum(form.onTime) : NaN;
  const onTimeOk = Number.isFinite(onTimeNum) && onTimeNum >= 50 && onTimeNum <= 100;
  const monthAllowed = Number.isFinite(availNum) && availNum >= 90 && availNum <= 100 ? (30 * 24 * 60 * (100 - availNum)) / 100 : null;
  const zones = form && !ZONES.some((z) => z.id === form.timeZoneId) ? [{ id: form.timeZoneId, label: form.timeZoneId }, ...ZONES] : ZONES;

  return (
    <div className="page narrow sla-settings">
      <Link to="/configuracoes" className="back-link"><Icon name="arrowLeft" size={14} /> Configurações</Link>
      <PageHeader
        title="SLA"
        subtitle={<>Prazos para resolver os incidentes e meta de disponibilidade das filiais. O resultado fica em <Link to="/sla">SLA</Link>.</>}
      />
      {data.error && <ErrorBox error={data.error} onRetry={data.reload} />}
      {data.loading && !d && <Loading />}
      {d && form && (
        <>
          {d.measuredSince && (
            <div className="alert alert-ok sla-measured" role="status"><Icon name="info" size={16} />
              <span><b>SLA medido desde {fmtDay(d.measuredSince)}.</b> Quedas anteriores não entram no % no prazo. Mudar os prazos só vale para incidentes novos — o passado não muda.</span></div>
          )}

          <section className="panel">
            <h2 className="panel-title"><Icon name="clock" size={18} /> Prazos por nível</h2>
            <p className="muted sla-lead">Tempo para resolver, contado da queda até a volta do equipamento. Em horas (aceita decimais: 0,5 = 30 min).</p>
            <div className="grid-3">
              <HoursField label="Crítico" value={form.critical} onChange={(v) => set('critical', v)} help="Link da filial ou equipamento marcado como crítico fora." />
              <HoursField label="Alto" value={form.high} onChange={(v) => set('high', v)} help="Qualquer outro equipamento fora." />
              <HoursField label="Atenção" value={form.warning} onChange={(v) => set('warning', v)} help="Problema leve: impressora sem papel, link lento." />
            </div>
          </section>

          <section className="panel">
            <h2 className="panel-title"><Icon name="history" size={18} /> Como contar o prazo</h2>
            <div className="segmented full" role="radiogroup" aria-label="Contar o prazo">
              <button type="button" role="radio" aria-checked={!form.businessHoursOnly} className={!form.businessHoursOnly ? 'active' : ''} onClick={() => set('businessHoursOnly', false)}>24 horas, todos os dias</button>
              <button type="button" role="radio" aria-checked={form.businessHoursOnly} className={form.businessHoursOnly ? 'active' : ''} onClick={() => set('businessHoursOnly', true)}>Só no horário comercial</button>
            </div>
            {form.businessHoursOnly && (
              <>
                <div className="grid-2">
                  <Field label="Início do expediente"><input type="time" value={form.businessStart} onChange={(e) => set('businessStart', e.target.value)} /></Field>
                  <Field label="Fim do expediente"><input type="time" value={form.businessEnd} onChange={(e) => set('businessEnd', e.target.value)} /></Field>
                </div>
                <div className="field">
                  <span>Dias de atendimento</span>
                  <div className="sla-days" role="group" aria-label="Dias de atendimento">
                    {DAYS.map((day) => (
                      <label key={day.v} className={`sla-day${form.businessDays.includes(day.v) ? ' on' : ''}`}>
                        <input type="checkbox" checked={form.businessDays.includes(day.v)} onChange={() => toggleDay(day.v)} />
                        {day.label}
                      </label>
                    ))}
                  </div>
                  <small className="help">Fora do expediente o cronômetro do prazo fica parado. Feriados não são descontados.</small>
                </div>
              </>
            )}
            <Field label="Fuso horário" help="Usado no horário comercial, no início/fim de cada mês e no envio do relatório mensal.">
              <select value={form.timeZoneId} onChange={(e) => set('timeZoneId', e.target.value)}>
                {zones.map((z) => <option key={z.id} value={z.id}>{z.label}</option>)}
              </select>
            </Field>
          </section>

          <section className="panel">
            <h2 className="panel-title"><Icon name="checkCircle" size={18} /> Metas</h2>
            <p className="muted sla-lead">Nos velocímetros da tela de SLA: verde na meta, laranja até 10 pontos abaixo, vermelho abaixo disso.</p>
            <div className="grid-2">
              <Field label="Meta de disponibilidade por filial (%)"
                help={monthAllowed != null ? <>= até <b>{fmtMinutes(monthAllowed)}</b> com o link fora num mês de 30 dias.</> : 'De 90 a 100.'}>
                <input inputMode="decimal" value={form.availability} onChange={(e) => set('availability', e.target.value)} className="sla-num" />
              </Field>
              <Field label="Meta de % no prazo (%)"
                help={onTimeOk ? <>Pelo menos <b>{fmtPct(onTimeNum)}</b> dos incidentes resolvidos dentro do prazo. Padrão 90.</> : 'De 50 a 100. Padrão 90.'}>
                <input inputMode="decimal" value={form.onTime} onChange={(e) => set('onTime', e.target.value)} className="sla-num" aria-label="Meta de % no prazo" />
              </Field>
            </div>
          </section>

          <section className="panel">
            <h2 className="panel-title"><Icon name="mail" size={18} /> Relatório mensal por e-mail</h2>
            <div className="switch-row">
              <span><b>Enviar o relatório todo mês</b><small className="help">No dia 1º, às 08:00 (no fuso acima), com o resultado do mês anterior.</small></span>
              <Switch checked={form.reportEnabled} onChange={(v) => set('reportEnabled', v)} label="Enviar o relatório mensal" />
            </div>
            <Field label="Destinatários" help={<>Um e-mail por linha (ou separados por vírgula). Até 20. Usa o servidor de <Link to="/configuracoes/email">E-mail</Link>.</>}>
              <textarea rows={3} value={form.reportRecipients} onChange={(e) => set('reportRecipients', e.target.value)} placeholder={'diretoria@empresa.com.br\nti@empresa.com.br'} spellCheck={false} />
            </Field>
          </section>

          <section className="panel">
            <h2 className="panel-title"><Icon name="tv" size={18} /> Quadro na TV</h2>
            <div className="switch-row">
              <span><b>Mostrar o quadro "SLA · prazos" na TV</b><small className="help">Aparece no painel só quando há incidente aberto, com o tempo que falta para vencer.</small></span>
              <Switch checked={form.showOnTv} onChange={(v) => set('showOnTv', v)} label="Mostrar o quadro de SLA na TV" />
            </div>
          </section>

          {error && <div className="alert alert-down" role="alert"><Icon name="alert" size={16} /><span>{error}</span></div>}
          {saved && <div className="alert alert-ok" role="status"><Icon name="checkCircle" size={16} /><span>Configurações de SLA salvas.</span></div>}
          <div className="form-actions sla-save">
            <button className="btn btn-primary" onClick={save} disabled={busy}>{busy ? 'Salvando…' : 'Salvar'}</button>
          </div>

          <section className="panel sla-send">
            <h2 className="panel-title"><Icon name="send" size={18} /> Enviar o relatório agora</h2>
            <p className="muted sla-lead">Manda o relatório do período escolhido para os destinatários salvos acima.{dirty && <b> Salve antes de enviar.</b>}</p>
            <div className="input-row">
              <select value={sendPeriod} onChange={(e) => setSendPeriod(e.target.value as SendPeriod)} aria-label="Período do relatório">
                {SEND_PERIODS.map((p) => <option key={p.key} value={p.key}>{p.label}</option>)}
              </select>
              <button className="btn btn-secondary" onClick={sendNow} disabled={sending}>
                <Icon name={sending ? 'refresh' : 'send'} size={15} className={sending ? 'spin' : undefined} /> {sending ? 'Enviando…' : 'Enviar agora'}
              </button>
            </div>
            {sent && (
              <div className={`alert ${sent.ok ? 'alert-ok' : 'alert-down'}`} role="status">
                <Icon name={sent.ok ? 'checkCircle' : 'alert'} size={16} />
                <span>{sent.ok
                  ? <>Relatório de <b>{sent.label}</b> enviado para {d.reportRecipients ?? 'os destinatários'}.</>
                  : <>Não foi possível enviar: {sent.error ?? 'erro desconhecido'}</>}</span>
              </div>
            )}
          </section>
        </>
      )}
    </div>
  );
}

function HoursField({ label, value, onChange, help }: { label: string; value: string; onChange: (v: string) => void; help: string }) {
  const h = parseNum(value);
  return (
    <Field label={label} help={help}>
      <div className="sla-hours">
        <input inputMode="decimal" value={value} onChange={(e) => onChange(e.target.value)} aria-label={`Prazo ${label} em horas`} />
        <span>{Number.isFinite(h) && h > 0 && !Number.isInteger(h) ? fmtMinutes(h * 60) : 'horas'}</span>
      </div>
    </Field>
  );
}

// SLA: formatação (pt-BR), rótulos e períodos usados nas telas de SLA e no quadro da TV.
import type { SlaCause, SlaLevel, SlaOutcome } from '../api';

export const LEVEL_LABELS: Record<SlaLevel, string> = { Critical: 'Crítico', High: 'Alto', Warning: 'Atenção' };
export const LEVEL_CLASS: Record<SlaLevel, string> = { Critical: 'sev-crit', High: 'sev-high', Warning: 'sev-warn' };
export const CAUSE_LABELS: Record<SlaCause, string> = { Ti: 'TI', Operadora: 'Operadora' };
export const OUTCOME_LABELS: Record<SlaOutcome, string> = {
  OpenOnTime: 'Em andamento', OpenLate: 'Vencido (aberto)', OnTime: 'No prazo', Late: 'Fora do prazo',
};

/**
 * Porcentagem: inteira → "92%", senão "92,5%" (até `digits` casas). Nunca arredonda para cima
 * (99,996% não vira "100%": nada de verde enganoso). null → "—".
 */
export function fmtPct(p: number | null | undefined, digits = 1): string {
  if (p == null || Number.isNaN(p)) return '—';
  const f = 10 ** digits;
  const v = Math.floor(p * f + 1e-9) / f;
  return `${v.toLocaleString('pt-BR', { minimumFractionDigits: 0, maximumFractionDigits: digits })}%`;
}

/** % no prazo igual ao do servidor (SlaRules.OnTimePercent): uma casa, para baixo, com inteiros (2 de 3 = 66,6%). */
export function onTimePercent(onTime: number, late: number): number | null {
  const total = onTime + late;
  return total > 0 ? Math.floor((onTime * 1000) / total) / 10 : null;
}

/** Duração em minutos: "45 min", "2 h 15 min", "4 h", "3 d 4 h". null → "—". */
export function fmtMinutes(minutes: number | null | undefined): string {
  if (minutes == null || Number.isNaN(minutes)) return '—';
  if (minutes > 0 && minutes < 0.5) return 'menos de 1 min';
  const m = Math.max(0, Math.round(minutes));
  if (m < 60) return `${m} min`;
  const h = Math.floor(m / 60);
  const r = m % 60;
  if (h < 48) return r ? `${h} h ${String(r).padStart(2, '0')} min` : `${h} h`;
  const d = Math.floor(h / 24);
  return h % 24 ? `${d} d ${h % 24} h` : `${d} d`;
}

/** Prazo em horas para exibir metas: 240 → "4 h", 30 → "30 min", 90 → "1 h 30 min". */
export function fmtTarget(minutes: number): string {
  if (minutes >= 60 && minutes % 60 === 0) return `${minutes / 60} h`;
  return fmtMinutes(minutes);
}

/** Tom do "% no prazo" (não há meta configurada para ele): ≥ 90 verde, ≥ 70 laranja, abaixo vermelho. */
export function onTimeTone(p: number | null | undefined): 'ok' | 'warn' | 'down' | 'unknown' {
  if (p == null) return 'unknown';
  return p >= 90 ? 'ok' : p >= 70 ? 'warn' : 'down';
}

/** Tom da disponibilidade comparada à meta: na meta = verde, abaixo = vermelho. */
export function availTone(p: number | null | undefined, target: number): 'ok' | 'down' | 'unknown' {
  if (p == null) return 'unknown';
  return p + 1e-9 >= target ? 'ok' : 'down';
}

// ---------- Datas ----------
const pad = (n: number) => String(n).padStart(2, '0');
/** Data local "yyyy-MM-dd". */
export const isoDate = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
/** "yyyy-MM-dd" → "dd/mm/aaaa". */
export function fmtIsoDate(iso: string): string {
  const [y, m, d] = iso.slice(0, 10).split('-');
  return `${d}/${m}/${y}`;
}
const dayFmt = new Intl.DateTimeFormat('pt-BR', { day: '2-digit', month: '2-digit', year: 'numeric' });
/** Instante ISO → "dd/mm/aaaa" no fuso do navegador. */
export const fmtDay = (iso: string) => dayFmt.format(new Date(iso));
const monthFmt = new Intl.DateTimeFormat('pt-BR', { month: 'long', year: 'numeric' });
const shortMonthFmt = new Intl.DateTimeFormat('pt-BR', { month: 'short' });
/** "2026-12" → "dez" (rótulo do gráfico) ou "dezembro de 2026". */
export function fmtMonth(yyyyMm: string, long = false): string {
  const [y, m] = yyyyMm.split('-').map(Number);
  const d = new Date(y, m - 1, 1);
  return long ? monthFmt.format(d) : shortMonthFmt.format(d).replace('.', '');
}

export type PeriodKey = 'mes' | 'mes-passado' | '90d' | 'custom';
export const PERIODS: { key: PeriodKey; label: string }[] = [
  { key: 'mes', label: 'Este mês' },
  { key: 'mes-passado', label: 'Mês passado' },
  { key: '90d', label: 'Últimos 90 dias' },
  { key: 'custom', label: 'Personalizado' },
];

/** Datas de um período pronto (o "até" é inclusivo), relativas a hoje. */
export function periodRange(key: Exclude<PeriodKey, 'custom'>, today = new Date()): { from: string; to: string } {
  const y = today.getFullYear(), m = today.getMonth();
  if (key === 'mes') return { from: isoDate(new Date(y, m, 1)), to: isoDate(today) };
  if (key === 'mes-passado') return { from: isoDate(new Date(y, m - 1, 1)), to: isoDate(new Date(y, m, 0)) };
  return { from: isoDate(new Date(y, m, today.getDate() - 89)), to: isoDate(today) };
}

/** Descrição do período para títulos: "dezembro de 2026" (mês inteiro ou mês corrente) ou "01/10/2026 a 03/12/2026". */
export function periodLabel(from: string, to: string): string {
  const [fy, fm, fd] = from.split('-').map(Number);
  const [ty, tm, td] = to.split('-').map(Number);
  const lastDay = new Date(ty, tm, 0).getDate();
  const today = new Date();
  const isCurrentMonth = ty === today.getFullYear() && tm === today.getMonth() + 1 && td === today.getDate();
  if (fy === ty && fm === tm && fd === 1 && (td === lastDay || isCurrentMonth)) return fmtMonth(`${fy}-${pad(fm)}`, true);
  return `${fmtIsoDate(from)} a ${fmtIsoDate(to)}`;
}

/** Tempo até o vencimento (relógio), para o cronômetro: "vence em 2 h 10 min" / "vencido há 20 min". */
export function dueText(dueAt: string | null, now: number): { text: string; late: boolean; ms: number } {
  if (!dueAt) return { text: '—', late: false, ms: 0 };
  const ms = new Date(dueAt).getTime() - now;
  const mins = Math.abs(ms) / 60000;
  return ms >= 0
    ? { text: mins < 1 ? 'vence agora' : `vence em ${fmtMinutes(mins)}`, late: false, ms }
    : { text: mins < 1 ? 'vencido agora' : `vencido há ${fmtMinutes(mins)}`, late: true, ms };
}

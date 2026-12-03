// SLA: formatação (pt-BR), rótulos e períodos usados nas telas de SLA e no quadro da TV.
import type { SlaCause, SlaIncidentRow, SlaLevel, SlaOutcome } from '../api';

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

// ---------- Mostradores (velocímetro e relógio do prazo) ----------
/** Meta de % no prazo quando o servidor não informa (servidor antigo). */
export const DEFAULT_ON_TIME_TARGET = 90;
/** Início da escala dos velocímetros (valores abaixo ficam no começo). */
export const ON_TIME_SCALE_MIN = 50;
export const AVAIL_SCALE_MIN = 95;

export type GoalZone = 'ok' | 'warn' | 'bad';
export const GOAL_LABELS: Record<GoalZone | 'none', string> = {
  ok: 'Dentro da meta', warn: 'Abaixo da meta', bad: 'Muito abaixo da meta', none: 'Sem dados',
};

/** Igual a SlaRules.GoalZone no servidor: na meta = ok; até 10 pontos abaixo (sem passar do início da escala) = warn; abaixo = bad. null = sem dados. */
export function goalZone(value: number | null | undefined, target: number, scaleMin: number): GoalZone | null {
  if (value == null || Number.isNaN(value)) return null;
  const warnFrom = Math.max(scaleMin, target - 10);
  return value + 1e-9 >= target ? 'ok' : value + 1e-9 >= warnFrom ? 'warn' : 'bad';
}

/** Velocímetro: ângulo (graus, 0 = 12 h) de um valor na escala min–100%, de −120° a +120°; fora da escala fica na ponta. */
export const GAUGE_START = -120;
export const GAUGE_END = 120;
export function gaugeAngle(value: number, scaleMin: number): number {
  const v = Math.max(scaleMin, Math.min(100, value));
  return GAUGE_START + ((v - scaleMin) / (100 - scaleMin)) * (GAUGE_END - GAUGE_START);
}

/** Ponto no círculo (graus, 0 = 12 h, sentido horário). */
export function polar(cx: number, cy: number, r: number, deg: number): [number, number] {
  const a = ((deg - 90) * Math.PI) / 180;
  return [cx + r * Math.cos(a), cy + r * Math.sin(a)];
}

/** Arco SVG no sentido horário de a0 a a1 (graus). */
export function arcPath(cx: number, cy: number, r: number, a0: number, a1: number): string {
  const [x0, y0] = polar(cx, cy, r, a0);
  const [x1, y1] = polar(cx, cy, r, a1);
  const f = (n: number) => Math.round(n * 100) / 100;
  return `M${f(x0)} ${f(y0)} A${r} ${r} 0 ${a1 - a0 > 180 ? 1 : 0} 1 ${f(x1)} ${f(y1)}`;
}

/**
 * Fração do prazo consumida por um incidente aberto (1 = venceu; 1,5 = passou meia volta do prazo).
 * Uma volta = targetMinutes (prazo efetivo em minutos contados). Antes do vencimento, o que falta é interpolado entre
 * o instante em que os dados chegaram (`fetchedAt`) e o vencimento — exato em 24 h e sem saltos no horário comercial.
 * Depois do vencimento, conta o tempo de relógio desde o vencimento (o mesmo do "estourou há").
 * null = sem prazo conhecido.
 */
export function deadlineUsed(i: SlaIncidentRow, now: number, fetchedAt: number): number | null {
  if (!i.dueAt) return null;
  const turn = i.targetMinutes ?? (i.remainingMinutes != null ? i.countedMinutes + i.remainingMinutes : null);
  const due = new Date(i.dueAt).getTime();
  if (now >= due || i.outcome === 'OpenLate') {
    if (!turn || turn <= 0) return 1; // servidor antigo: só sabemos que venceu
    return 1 + Math.max(0, now - due) / 60000 / turn;
  }
  if (!turn || turn <= 0) return null;
  const remaining0 = i.remainingMinutes ?? (due - fetchedAt) / 60000;
  const span = due - fetchedAt;
  const remaining = span > 0 ? remaining0 * Math.min(1, (due - now) / span) : remaining0;
  return Math.max(0, Math.min(1, 1 - remaining / turn));
}

/** Cor do relógio do prazo: verde até 75%, laranja até vencer, vermelho depois. */
export function clockZone(used: number): GoalZone {
  return used >= 1 ? 'bad' : used >= 0.75 ? 'warn' : 'ok';
}

/** "NN% do prazo" (para baixo: 99,6% não vira 100% antes de vencer). */
export const fmtUsed = (used: number) => `${Math.floor(used * 100 + 1e-9)}% do prazo`;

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

/** Tempo até o vencimento (relógio), para o cronômetro: "vence em 2 h 10 min" / "estourou há 20 min". */
export function dueText(dueAt: string | null, now: number): { text: string; late: boolean; ms: number } {
  if (!dueAt) return { text: '—', late: false, ms: 0 };
  const ms = new Date(dueAt).getTime() - now;
  const mins = Math.abs(ms) / 60000;
  return ms >= 0
    ? { text: mins < 1 ? 'vence agora' : `vence em ${fmtMinutes(mins)}`, late: false, ms }
    : { text: mins < 1 ? 'estourou agora' : `estourou há ${fmtMinutes(mins)}`, late: true, ms };
}

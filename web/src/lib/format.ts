// Formatação de datas/durações em pt-BR.

const timeFmt = new Intl.DateTimeFormat('pt-BR', { hour: '2-digit', minute: '2-digit' });
const dateTimeFmt = new Intl.DateTimeFormat('pt-BR', {
  day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit',
});

export function fmtTime(iso: string | null | undefined): string {
  if (!iso) return '—';
  return timeFmt.format(new Date(iso));
}

export function fmtDateTime(iso: string | null | undefined): string {
  if (!iso) return '—';
  return dateTimeFmt.format(new Date(iso));
}

/** Duração legível: "45 s", "12 min", "2 h 05 min", "3 d 4 h". */
export function fmtDuration(totalSeconds: number): string {
  const s = Math.max(0, Math.round(totalSeconds));
  if (s < 60) return `${s} s`;
  const m = Math.floor(s / 60);
  if (m < 60) return `${m} min`;
  const h = Math.floor(m / 60);
  if (h < 24) return `${h} h ${String(m % 60).padStart(2, '0')} min`;
  const d = Math.floor(h / 24);
  return `${d} d ${h % 24} h`;
}

/** "há 12 min" a partir de uma data ISO, relativo a `now` (ms). */
export function fmtAgo(iso: string | null | undefined, now: number): string {
  if (!iso) return '';
  const secs = (now - new Date(iso).getTime()) / 1000;
  if (secs < 60) return 'agora';
  return `há ${fmtDuration(secs)}`;
}

export function secondsBetween(fromIso: string, toIso: string | null, now: number): number {
  const end = toIso ? new Date(toIso).getTime() : now;
  return (end - new Date(fromIso).getTime()) / 1000;
}

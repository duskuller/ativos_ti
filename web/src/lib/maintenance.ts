// Janela de manutenção e vencimentos: textos e tons compartilhados pelas telas.
const timeFmt = new Intl.DateTimeFormat('pt-BR', { hour: '2-digit', minute: '2-digit' });
const dayTimeFmt = new Intl.DateTimeFormat('pt-BR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' });

/** "Em manutenção até 18:00" (hoje) ou "até 23/12 08:00". */
export function maintenanceLabel(until: string, now = Date.now()): string {
  const d = new Date(until);
  const sameDay = new Date(now).toDateString() === d.toDateString();
  return `Em manutenção até ${sameDay ? timeFmt.format(d) : dayTimeFmt.format(d)}`;
}

/** Igual a ExpiryRules.Describe do servidor. */
export function describeExpiry(daysLeft: number): string {
  if (daysLeft < -1) return `vencida há ${-daysLeft} dias`;
  if (daysLeft === -1) return 'vencida há 1 dia';
  if (daysLeft === 0) return 'vence hoje';
  if (daysLeft === 1) return 'vence amanhã';
  return `vence em ${daysLeft} dias`;
}

/** Vencida = vermelho; até 30 dias = amarelo; até 60 = azul; depois = verde. */
export function expiryTone(daysLeft: number): 'down' | 'warn' | 'maint' | 'ok' {
  if (daysLeft < 0) return 'down';
  if (daysLeft <= 30) return 'warn';
  if (daysLeft <= 60) return 'maint';
  return 'ok';
}

/** "2027-01-10" → "10/01/2027" (sem fuso: é uma data). */
export function fmtDateOnly(iso: string): string {
  const [y, m, d] = iso.split('-');
  return `${d}/${m}/${y}`;
}

/** Valor para <input type="datetime-local"> na hora local. */
export function toLocalInput(d: Date): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`;
}

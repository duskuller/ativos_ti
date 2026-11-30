// Rótulos amigáveis e cores por status/categoria.
import type { CheckMethod, DeviceCategory, DeviceStatus, SiteStatus } from '../api/types';

export const CATEGORY_LABELS: Record<DeviceCategory, string> = {
  Link: 'Links',
  Firewall: 'Firewalls / Roteadores',
  Switch: 'Switches',
  Printer: 'Impressoras',
  IpPhone: 'Telefones IP',
  AccessPoint: 'Access Points',
  Camera: 'Câmeras',
  Server: 'Servidores',
  Other: 'Outros',
};

export const CATEGORY_ORDER: DeviceCategory[] = [
  'Link', 'Firewall', 'Switch', 'Printer', 'IpPhone', 'AccessPoint', 'Camera', 'Server', 'Other',
];

/** Porta TCP sugerida por categoria (usada quando o ping falha ou método = Porta TCP). */
export const DEFAULT_TCP_PORT: Partial<Record<DeviceCategory, number>> = {
  Printer: 9100,
  IpPhone: 5060,
  Switch: 22,
  Firewall: 443,
  AccessPoint: 443,
  Camera: 554,
};

export const METHOD_LABELS: Record<CheckMethod, string> = {
  Auto: 'Automático (ping, porta se falhar)',
  Icmp: 'Ping',
  Tcp: 'Porta TCP',
};

export const DEVICE_STATUS_LABELS: Record<DeviceStatus, string> = {
  Up: 'Operando',
  Degraded: 'Com alerta',
  Down: 'Fora',
  Unreachable: 'Sem acesso',
  Unknown: 'Desconhecido',
};

export const SITE_STATUS_LABELS: Record<SiteStatus, string> = {
  Ok: 'Tudo ok',
  Warning: 'Com problema',
  LinkDown: 'Link fora',
  Unknown: 'Sem dados',
};

/** Nome da classe CSS de tom (ok | warn | down | unknown). */
export type Tone = 'ok' | 'warn' | 'down' | 'unknown';

export function deviceTone(s: DeviceStatus | null | undefined): Tone {
  switch (s) {
    case 'Up': return 'ok';
    case 'Degraded': return 'warn';
    case 'Down': return 'down';
    default: return 'unknown';
  }
}

export function siteTone(s: SiteStatus): Tone {
  switch (s) {
    case 'Ok': return 'ok';
    case 'Warning': return 'warn';
    case 'LinkDown': return 'down';
    default: return 'unknown';
  }
}

export const TONE_COLORS: Record<Tone, string> = {
  ok: '#22c55e',
  warn: '#f59e0b',
  down: '#ef4444',
  unknown: '#64748b',
};

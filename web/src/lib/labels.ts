// Rótulos amigáveis e cores por status/categoria.
import type { CheckMethod, DeviceCategory, DeviceStatus, LinkRole, SiteStatus } from '../api/types';

/** Rótulos dos tipos — iguais aos do servidor (NetMap.Shared CategoryInfo.Label). */
export const CATEGORY_LABELS: Record<DeviceCategory, string> = {
  Link: 'Links',
  Firewall: 'Firewalls / Roteadores',
  Switch: 'Switches',
  Printer: 'Impressoras',
  IpPhone: 'Telefones IP',
  AccessPoint: 'Antenas / Wi-Fi',
  Camera: 'Câmeras IP',
  Server: 'Servidores',
  Desktop: 'Desktops',
  Notebook: 'Notebooks',
  Tv: 'TVs',
  Scale: 'Balanças',
  BarcodeReader: 'Leitores de código de barras',
  Ups: 'Nobreaks',
  FiscalSat: 'SAT / NFC-e',
  Pos: 'PDVs / Caixas',
  Recorder: 'DVR / NVR',
  TimeClock: 'Relógios de ponto',
  AccessControl: 'Controle de acesso',
  TemperatureSensor: 'Sensores de temperatura',
  Radio: 'Rádios / enlaces',
  Pbx: 'Centrais telefônicas (PABX)',
  Storage: 'Storage / NAS',
  Other: 'Outros',
};

/** Nomes padrão (antes de a empresa renomear). */
export const DEFAULT_CATEGORY_LABELS: Readonly<Record<DeviceCategory, string>> = { ...CATEGORY_LABELS };

/** Aplica os nomes que a empresa deu aos tipos (Configurações → O que monitorar). Ausente = nome padrão. */
export function applyCategoryLabels(custom: Partial<Record<DeviceCategory, string>> | undefined | null) {
  for (const k of Object.keys(DEFAULT_CATEGORY_LABELS) as DeviceCategory[]) {
    CATEGORY_LABELS[k] = custom?.[k] || DEFAULT_CATEGORY_LABELS[k];
  }
}

/** Ordem de exibição (igual a CategoryInfo.DisplayOrder no servidor). */
export const CATEGORY_ORDER: DeviceCategory[] = [
  'Link', 'Firewall', 'Switch', 'AccessPoint', 'Radio', 'Ups', 'Pos', 'FiscalSat', 'Printer', 'IpPhone',
  'Pbx', 'Camera', 'Recorder', 'Desktop', 'Notebook', 'Server', 'Storage', 'Tv', 'Scale', 'BarcodeReader',
  'TimeClock', 'AccessControl', 'TemperatureSensor', 'Other',
];

/** Ícone de cada tipo (igual a CategoryInfo.Icon no servidor). */
export const CATEGORY_ICONS: Record<DeviceCategory, string> = {
  Link: 'link', Firewall: 'shield', Switch: 'switch', Printer: 'printer', IpPhone: 'phone',
  AccessPoint: 'wifi', Camera: 'camera', Server: 'server', Desktop: 'desktop', Notebook: 'laptop', Scale: 'scale',
  BarcodeReader: 'barcode', Tv: 'tv', Other: 'box',
  Ups: 'battery', FiscalSat: 'receipt', Pos: 'pos', Recorder: 'recorder', TimeClock: 'clock', AccessControl: 'door',
  TemperatureSensor: 'thermometer', Radio: 'antenna', Pbx: 'pbx', Storage: 'database',
};

/** Porta TCP sugerida por categoria (usada quando o ping falha ou método = Porta TCP). Tipos novos: nenhuma. */
export const DEFAULT_TCP_PORT: Partial<Record<DeviceCategory, number>> = {
  Printer: 9100,
  IpPhone: 5060,
  Switch: 22,
  Firewall: 443,
  AccessPoint: 443,
  Camera: 554,
  Recorder: 554,
  Pbx: 5060,
  Storage: 445,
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

export const LINK_ROLE_LABELS: Record<LinkRole, string> = {
  Primary: 'Principal',
  Backup: 'Backup',
};

/** Etiqueta do link nas listas: "LINK · PRINCIPAL" / "LINK · BACKUP". */
export const linkTag = (role: LinkRole | null | undefined) => `LINK · ${LINK_ROLE_LABELS[role ?? 'Primary'].toUpperCase()}`;

/**
 * Resumo do link: "Vivo · Principal · 200 Mb · circ. ABC123".
 * provider null = link sem operadora ("Sem operadora · …"); undefined = operadoras não carregadas (omite).
 */
export function linkSummary(l: { linkRole?: LinkRole | null; circuitId?: string | null; bandwidthMbps?: number | null }, provider: string | null | undefined): string {
  return [
    provider === undefined ? null : provider || 'Sem operadora',
    LINK_ROLE_LABELS[l.linkRole ?? 'Primary'],
    l.bandwidthMbps != null ? `${l.bandwidthMbps.toLocaleString('pt-BR')} Mb` : null,
    l.circuitId ? `circ. ${l.circuitId}` : null,
  ].filter(Boolean).join(' · ');
}

/**
 * Nome da operadora pelo id: null = link sem operadora; undefined = lista não carregada (erro/carregando)
 * ou operadora desconhecida — nunca afirmar "sem operadora" sem saber.
 */
export function providerLookup(list: { id: string; name: string }[] | null | undefined) {
  return (id: string | null | undefined): string | null | undefined => {
    if (!list) return undefined;
    if (!id) return null;
    return list.find((p) => p.id === id)?.name;
  };
}

/** Links na ordem de exibição: principal primeiro, depois nome. */
export function sortLinks<T extends { linkRole?: LinkRole | null; name: string }>(list: T[]): T[] {
  return [...list].sort((a, b) => Number(a.linkRole === 'Backup') - Number(b.linkRole === 'Backup') || a.name.localeCompare(b.name, 'pt-BR'));
}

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

/** Cores (preenchimento) do tema claro — mapa e marcadores. */
export const TONE_COLORS: Record<Tone, string> = {
  ok: '#34c759',
  warn: '#ff9500',
  down: '#ff3b30',
  unknown: '#8e8e93',
};

/** Horas do contrato: 4 → "4 h"; 0,5 → "0,5 h". */
export const fmtHours = (h: number) => `${h.toLocaleString('pt-BR', { maximumFractionDigits: 2 })} h`;

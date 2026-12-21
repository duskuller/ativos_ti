// Regras de apresentação das filiais no painel (Destaques / Completa): gravidade, ordem estável, textos.
import { useMemo, useRef } from 'react';
import type { DashboardSnapshot, DeviceStatus, GroupDef, SiteItemView, SiteView } from '../../api/types';
import { DEVICE_STATUS_LABELS } from '../../lib/labels';

/** Tom visual da filial: down = link fora ou item fora; warn = só alertas; ok; nodata = sem dados. */
export type SiteTone = 'down' | 'warn' | 'ok' | 'nodata';

export const itemsOf = (s: SiteView): SiteItemView[] => s.items ?? [];

/** Algum link da filial com o aviso "link quase cheio" ativo (velocidade dos links). */
export const hasFullLink = (s: SiteView) => (s.links ?? []).some((l) => l.trafficFull);

export function isProblem(s: SiteView) {
  return s.status === 'LinkDown' || s.status === 'Warning' || (s.status === 'Ok' && hasFullLink(s));
}

/**
 * Links fora que não derrubam a filial: com algum link no ar (Operando/Com alerta), os links Fora
 * contam como atenção (laranja, "no backup"), não como item fora.
 */
function backedUpLinkIds(s: SiteView): Set<string> {
  const links = s.links ?? [];
  if (!links.some((l) => l.status === 'Up' || l.status === 'Degraded')) return new Set();
  return new Set(links.filter((l) => l.status === 'Down').map((l) => l.deviceId));
}

/** Algum item realmente Fora (ignora o link fora com outro link segurando a filial). */
function hasDownItem(s: SiteView): boolean {
  const ignore = backedUpLinkIds(s);
  return itemsOf(s).some((i) => i.status === 'Down' && !ignore.has(i.deviceId));
}

/** Pior item (para o selo): vermelho se a filial está com link fora ou algum item está Fora. */
export function siteTone(s: SiteView): SiteTone {
  if (s.status === 'LinkDown') return 'down';
  if (s.status === 'Warning') return hasDownItem(s) ? 'down' : 'warn';
  if (s.status === 'Ok') return hasFullLink(s) ? 'warn' : 'ok';
  return 'nodata';
}

/** Ordem de gravidade: LinkDown → Warning com item Fora → Warning → Ok → Sem dados. */
export function siteRank(s: SiteView): number {
  switch (s.status) {
    case 'LinkDown': return 0;
    case 'Warning': return hasDownItem(s) ? 1 : 2;
    case 'Ok': return hasFullLink(s) ? 2 : 3;
    default: return 4;
  }
}

export const itemTone = (i: SiteItemView): 'down' | 'warn' => (i.status === 'Down' ? 'down' : 'warn');

/** Motivo exibido para um item (o servidor manda o texto pronto; senão, o status). */
export const itemReason = (i: SiteItemView) => i.reason || DEVICE_STATUS_LABELS[i.status as DeviceStatus];

/** "Filial Natal" → "Natal" (só para exibir nos blocos compactos). */
export const shortName = (name: string) => name.replace(/^Filial\s+/i, '') || name;

const collator = new Intl.Collator('pt-BR', { sensitivity: 'base', numeric: true });

const HOLD_MS = 120_000;

/**
 * Ordena as filiais por gravidade com estabilidade: quem PIORA sobe na hora; quem MELHORA mantém
 * a posição anterior por 120 s antes de descer (evita a TV "pulando" quando algo oscila).
 */
export function useStableOrder(sites: SiteView[], now: number): SiteView[] {
  const memory = useRef(new Map<string, { rank: number; holdUntil: number }>());
  return useMemo(() => {
    const mem = memory.current;
    const t = Date.now();
    const ranked = sites.map((s) => {
      const r = siteRank(s);
      const prev = mem.get(s.id);
      let shown = r;
      if (prev && r > prev.rank) {
        if (prev.holdUntil === 0) prev.holdUntil = t + HOLD_MS;
        if (t < prev.holdUntil) shown = prev.rank;
        else mem.set(s.id, { rank: r, holdUntil: 0 });
      } else {
        mem.set(s.id, { rank: r, holdUntil: 0 });
      }
      return { s, shown };
    });
    const ids = new Set(sites.map((s) => s.id));
    for (const id of mem.keys()) if (!ids.has(id)) mem.delete(id);
    ranked.sort((a, b) => a.shown - b.shown || collator.compare(a.s.name, b.s.name));
    return ranked.map((x) => x.s);
    // `now` força reavaliar quando o tempo de espera acaba.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sites, now]);
}

export function groupIndex(snapshot: DashboardSnapshot): Map<string, GroupDef> {
  return new Map((snapshot.groups ?? []).map((g) => [g.key, g]));
}

/** "07:12" (ou "1:07:12" depois de 1 hora) desde `iso`. */
export function fmtTimer(iso: string | null, now: number): string {
  if (!iso) return '—';
  const s = Math.max(0, Math.floor((now - new Date(iso).getTime()) / 1000));
  const h = Math.floor(s / 3600);
  const mm = String(Math.floor((s % 3600) / 60)).padStart(2, '0');
  const ss = String(s % 60).padStart(2, '0');
  return h > 0 ? `${h}:${mm}:${ss}` : `${mm}:${ss}`;
}

/** "há 7 min" / "há 1 h 05 min" / "agora". */
export function fmtMinAgo(iso: string | null | undefined, now: number): string {
  if (!iso) return '';
  const m = Math.floor((now - new Date(iso).getTime()) / 60000);
  if (m < 1) return 'agora';
  if (m < 60) return `há ${m} min`;
  return `há ${Math.floor(m / 60)} h ${String(m % 60).padStart(2, '0')} min`;
}

export const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

/** Item que representa o link da filial (porta de entrada), se houver. */
export const gatewayItem = (s: SiteView) => itemsOf(s).find((i) => i.isGateway) ?? null;

/** Subtítulo do cartão (Destaques). */
export function cardSubtitle(s: SiteView, now: number): string {
  if (s.status === 'LinkDown') return `Link fora${s.linkDownSince ? ` · ${fmtMinAgo(s.linkDownSince, now)}` : ''}`;
  const items = itemsOf(s);
  if (items.length === 1 && items[0].isGateway && items[0].status === 'Degraded') return 'Link instável';
  if (items.length === 0) return s.problems > 0 ? plural(s.problems, 'item com problema', 'itens com problema') : 'Com problema';
  return plural(items.length, 'item com problema', 'itens com problema');
}

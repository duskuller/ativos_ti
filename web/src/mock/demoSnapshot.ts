// Snapshot de demonstração (usado só quando a URL tem ?mock=1).
// Útil para demos e para conferir o layout sem servidor/agente.
// Extras: ?mock=1&agent=off (agente parado) | ?mock=1&agent=none (nenhum agente).
import type { CategoryView, DashboardSnapshot, DeviceCategory, EventView, ProblemView, SiteView } from '../api/types';
import { CATEGORY_LABELS } from '../lib/labels';

const minAgo = (m: number) => new Date(Date.now() - m * 60_000).toISOString();

type SiteSeed = [id: string, name: string, city: string, state: string, lat: number, lon: number];
const SITES: SiteSeed[] = [
  ['s-for', 'Matriz Fortaleza', 'Fortaleza', 'CE', -3.7319, -38.5267],
  ['s-rec', 'Recife', 'Recife', 'PE', -8.0476, -34.877],
  ['s-nat', 'Natal', 'Natal', 'RN', -5.7945, -35.211],
  ['s-jpa', 'João Pessoa', 'João Pessoa', 'PB', -7.1195, -34.845],
  ['s-ssa', 'Salvador', 'Salvador', 'BA', -12.9714, -38.5014],
  ['s-mcz', 'Maceió', 'Maceió', 'AL', -9.6658, -35.7353],
  ['s-aju', 'Aracaju', 'Aracaju', 'SE', -10.9472, -37.0731],
  ['s-the', 'Teresina', 'Teresina', 'PI', -5.092, -42.8038],
  ['s-slz', 'São Luís', 'São Luís', 'MA', -2.5307, -44.3068],
  ['s-cpv', 'Campina Grande', 'Campina Grande', 'PB', -7.2307, -35.8817],
];

const siteName = (id: string) => SITES.find((s) => s[0] === id)![1];

function problem(
  siteId: string, sector: string, deviceName: string, ip: string,
  status: 'Down' | 'Degraded' | 'Unreachable', reason: string, sinceMin: number, isCritical = false,
): ProblemView {
  return {
    deviceId: `${siteId}-${deviceName}`, siteId, siteName: siteName(siteId), sector, deviceName, ip,
    status, reason, since: minAgo(sinceMin), isCritical,
  };
}

/** Problemas ativos por categoria (Unreachable entra só na contagem cinza). */
const PROBLEMS: Partial<Record<DeviceCategory, ProblemView[]>> = {
  Link: [
    problem('s-ssa', 'TI', 'Link Oi Fibra 200M', '10.20.0.1', 'Down', 'Sem resposta (3 falhas seguidas)', 23, true),
    problem('s-nat', 'TI', 'Link Claro 100M', '10.30.0.1', 'Degraded', 'Latência alta: 420 ms · perda 8%', 6, true),
  ],
  Switch: [
    problem('s-jpa', 'Administrativo', 'SW-ADM-01', '10.40.1.2', 'Down', 'Travado ou IP alterado (porta Gi1/0/24 acesa)', 41, true),
  ],
  Printer: [
    problem('s-rec', 'Financeiro', 'Impressora Financeiro', '10.10.5.21', 'Degraded', 'Sem papel', 14),
    problem('s-for', 'RH', 'HP M428 RH', '10.1.5.30', 'Degraded', 'Toner baixo (8%)', 95),
    problem('s-mcz', 'Recepção', 'Brother Recepção', '10.50.5.12', 'Down', 'Desligada ou cabo desconectado (porta 12 apagada)', 7),
  ],
  IpPhone: [
    problem('s-mcz', 'Comercial', 'Ramal 2041', '10.50.7.41', 'Down', 'Sem resposta na porta 5060', 18),
  ],
  Camera: [
    problem('s-cpv', 'Estacionamento', 'CAM-EST-02', '10.60.9.12', 'Down', 'Sem resposta', 132),
  ],
};

/** [total, unreachable] por categoria. */
const COUNTS: Record<DeviceCategory, [number, number]> = {
  Link: [10, 0],
  Firewall: [10, 1],
  Switch: [24, 3],
  Printer: [31, 4],
  IpPhone: [86, 12],
  AccessPoint: [28, 3],
  Camera: [40, 5],
  Server: [6, 0],
  Other: [0, 0],
};

export function buildDemoSnapshot(agentMode: string | null = null): DashboardSnapshot {
  const categories: CategoryView[] = (Object.keys(COUNTS) as DeviceCategory[])
    .filter((c) => COUNTS[c][0] > 0)
    .map((c) => {
      const items = PROBLEMS[c] ?? [];
      const [total, unreachable] = COUNTS[c];
      return {
        category: c, label: CATEGORY_LABELS[c], total, unreachable,
        problems: items.length, up: total - items.length - unreachable, items,
      };
    });

  const siteStats: Record<string, Partial<SiteView>> = {
    's-for': { total: 62, up: 61, problems: 1, linkLatencyMs: 2, linkLossPercent: 0 },
    's-rec': { total: 30, up: 29, problems: 1, linkLatencyMs: 18, linkLossPercent: 0 },
    's-nat': { total: 22, up: 21, problems: 1, linkStatus: 'Degraded', linkLatencyMs: 420, linkLossPercent: 8 },
    's-jpa': { total: 26, up: 25, problems: 1, linkLatencyMs: 22, linkLossPercent: 0 },
    's-ssa': { total: 29, up: 0, problems: 1, unreachable: 28, status: 'LinkDown', linkStatus: 'Down', linkLatencyMs: null, linkLossPercent: 100, linkDownSince: minAgo(23) },
    's-mcz': { total: 18, up: 16, problems: 2, linkLatencyMs: 31, linkLossPercent: 0 },
    's-aju': { total: 16, up: 16, problems: 0, linkLatencyMs: 35, linkLossPercent: 0 },
    's-the': { total: 20, up: 20, problems: 0, linkLatencyMs: 28, linkLossPercent: 0 },
    's-slz': { total: 19, up: 19, problems: 0, linkLatencyMs: 41, linkLossPercent: 1 },
    's-cpv': { total: 14, up: 13, problems: 1, linkLatencyMs: 25, linkLossPercent: 0 },
  };

  const sites: SiteView[] = SITES.map(([id, name, city, state, lat, lon]) => {
    const st = siteStats[id];
    return {
      id, name, city, state, lat, lon, isHq: id === 's-for',
      status: st.status ?? ((st.problems ?? 0) > 0 ? 'Warning' : 'Ok'),
      linkStatus: st.linkStatus ?? 'Up',
      linkLatencyMs: st.linkLatencyMs ?? null,
      linkLossPercent: st.linkLossPercent ?? null,
      linkDownSince: st.linkDownSince ?? null,
      total: st.total ?? 0, up: st.up ?? 0, problems: st.problems ?? 0, unreachable: st.unreachable ?? 0,
    };
  });

  const ev = (min: number, site: string, device: string, status: EventView['status'], reason: string | null, endedMinAgo?: number): EventView => ({
    at: minAgo(min), siteName: site, deviceName: device, status, reason,
    ended: endedMinAgo !== undefined, endedAt: endedMinAgo !== undefined ? minAgo(endedMinAgo) : null,
  });

  const recentEvents: EventView[] = [
    ev(6, 'Natal', 'Link Claro 100M', 'Degraded', 'Latência alta: 420 ms'),
    ev(7, 'Maceió', 'Brother Recepção', 'Down', 'Desligada ou cabo desconectado'),
    ev(14, 'Recife', 'Impressora Financeiro', 'Degraded', 'Sem papel'),
    ev(31, 'Aracaju', 'Link Vivo 100M', 'Down', 'Sem resposta', 19),
    ev(18, 'Maceió', 'Ramal 2041', 'Down', 'Sem resposta na porta 5060'),
    ev(23, 'Salvador', 'Link Oi Fibra 200M', 'Down', 'Sem resposta'),
    ev(41, 'João Pessoa', 'SW-ADM-01', 'Down', 'Travado ou IP alterado'),
    ev(58, 'Teresina', 'AP-Corredor', 'Down', 'Sem resposta', 50),
  ];

  const unreachable = categories.reduce((a, c) => a + c.unreachable, 0);
  const problems = categories.reduce((a, c) => a + c.problems, 0);
  const devices = categories.reduce((a, c) => a + c.total, 0);

  return {
    tenantName: 'Grupo Nordeste Atacado',
    generatedAt: new Date().toISOString(),
    agent: {
      anyAgent: agentMode !== 'none',
      online: agentMode !== 'off' && agentMode !== 'none',
      lastSeen: agentMode === 'none' ? null : agentMode === 'off' ? minAgo(4) : minAgo(0),
    },
    totals: { devices, up: devices - problems - unreachable, problems, unreachable, sitesLinkDown: 1 },
    sites,
    categories,
    recentEvents,
  };
}

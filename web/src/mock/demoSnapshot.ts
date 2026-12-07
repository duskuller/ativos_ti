// Snapshot de demonstração (usado só quando a URL tem ?mock=1).
// Útil para demos e para conferir o layout sem servidor/agente (54 filiais do Nordeste).
// Extras: ?mock=1&agent=off (agente parado) | ?mock=1&agent=none (nenhum agente) | ?mock=1&cenario=ok (tudo ok)
// | ?mock=1&cenario=muitos (13 filiais com problema, para conferir se cabe na TV)
// | ?mock=1&cenario=servidores (35 servidores: 3 com problema + 32 operando).
// Filial João Pessoa: link principal (Vivo) fora, funcionando no backup (Claro).
import type {
  ServerView,
  CategoryView, DashboardSnapshot, DeviceCategory, DeviceStatus, EventView, GroupDef, ProblemView, SiteGroupView,
  SiteItemView, SiteView,
} from '../api/types';
import { CATEGORY_ICONS, CATEGORY_LABELS } from '../lib/labels';

const minAgo = (m: number) => new Date(Date.now() - m * 60_000).toISOString();

/** [nome, cidade, UF, lat, lon] */
type Seed = [string, string, string, number, number];
const STORES: Seed[] = [
  ['Matriz Fortaleza', 'Fortaleza', 'CE', -3.7319, -38.5267],
  ['Filial Teresina', 'Teresina', 'PI', -5.092, -42.8038],
  ['Filial Salvador', 'Salvador', 'BA', -12.9714, -38.5014],
  ['Filial Maceió', 'Maceió', 'AL', -9.6658, -35.7353],
  ['Filial Natal', 'Natal', 'RN', -5.7945, -35.211],
  ['Filial Recife', 'Recife', 'PE', -8.0476, -34.877],
  ['Filial João Pessoa', 'João Pessoa', 'PB', -7.1195, -34.845],
  ['Filial Aracaju', 'Aracaju', 'SE', -10.9472, -37.0731],
  ['Filial São Luís', 'São Luís', 'MA', -2.5307, -44.3068],
  ['Filial Campina Grande', 'Campina Grande', 'PB', -7.2307, -35.8817],
  ['Filial Juazeiro do Norte', 'Juazeiro do Norte', 'CE', -7.2131, -39.3151],
  ['Filial Petrolina', 'Petrolina', 'PE', -9.3887, -40.5027],
  ['Filial Fortaleza Aldeota', 'Fortaleza', 'CE', -3.7365, -38.5003],
  ['Filial Fortaleza Messejana', 'Fortaleza', 'CE', -3.8297, -38.4917],
  ['Filial Caucaia', 'Caucaia', 'CE', -3.7361, -38.6531],
  ['Filial Maracanaú', 'Maracanaú', 'CE', -3.8767, -38.6256],
  ['Filial Sobral', 'Sobral', 'CE', -3.6889, -40.3497],
  ['Filial Crato', 'Crato', 'CE', -7.2342, -39.4094],
  ['Filial Iguatu', 'Iguatu', 'CE', -6.3597, -39.2986],
  ['Filial Mossoró', 'Mossoró', 'RN', -5.1878, -37.3442],
  ['Filial Parnamirim', 'Parnamirim', 'RN', -5.9156, -35.2628],
  ['Filial Caicó', 'Caicó', 'RN', -6.4594, -37.0975],
  ['Filial Patos', 'Patos', 'PB', -7.0244, -37.28],
  ['Filial Sousa', 'Sousa', 'PB', -6.7592, -38.2311],
  ['Filial Bayeux', 'Bayeux', 'PB', -7.125, -34.9325],
  ['Filial Olinda', 'Olinda', 'PE', -8.0089, -34.8553],
  ['Filial Jaboatão', 'Jaboatão', 'PE', -8.1128, -35.0147],
  ['Filial Caruaru', 'Caruaru', 'PE', -8.2836, -35.9761],
  ['Filial Garanhuns', 'Garanhuns', 'PE', -8.8903, -36.4928],
  ['Filial Paulista', 'Paulista', 'PE', -7.9408, -34.8728],
  ['Filial Arapiraca', 'Arapiraca', 'AL', -9.7525, -36.6611],
  ['Filial Palmeira dos Índios', 'Palmeira dos Índios', 'AL', -9.4056, -36.6328],
  ['Filial Lagarto', 'Lagarto', 'SE', -10.9172, -37.65],
  ['Filial Itabaiana', 'Itabaiana', 'SE', -10.685, -37.4253],
  ['Filial Feira de Santana', 'Feira de Santana', 'BA', -12.2664, -38.9663],
  ['Filial Vitória da Conquista', 'Vitória da Conquista', 'BA', -14.8619, -40.8444],
  ['Filial Camaçari', 'Camaçari', 'BA', -12.6996, -38.3263],
  ['Filial Ilhéus', 'Ilhéus', 'BA', -14.7936, -39.0464],
  ['Filial Itabuna', 'Itabuna', 'BA', -14.7856, -39.2803],
  ['Filial Barreiras', 'Barreiras', 'BA', -12.1528, -44.99],
  ['Filial Juazeiro', 'Juazeiro', 'BA', -9.4167, -40.5033],
  ['Filial Lauro de Freitas', 'Lauro de Freitas', 'BA', -12.8978, -38.3214],
  ['Filial Parnaíba', 'Parnaíba', 'PI', -2.9047, -41.7767],
  ['Filial Picos', 'Picos', 'PI', -7.0769, -41.4669],
  ['Filial Floriano', 'Floriano', 'PI', -6.7669, -43.0225],
  ['Filial Imperatriz', 'Imperatriz', 'MA', -5.5264, -47.4917],
  ['Filial Caxias', 'Caxias', 'MA', -4.8589, -43.3561],
  ['Filial Timon', 'Timon', 'MA', -5.0942, -42.8367],
  ['Filial Bacabal', 'Bacabal', 'MA', -4.2247, -44.78],
  ['Filial Codó', 'Codó', 'MA', -4.4553, -43.8856],
  ['Filial Santa Inês', 'Santa Inês', 'MA', -3.6667, -45.38],
  ['Filial Balsas', 'Balsas', 'MA', -7.5325, -46.0356],
  ['Filial Fortaleza Benfica', 'Fortaleza', 'CE', -3.7406, -38.5397],
  ['Filial Aracaju Jardins', 'Aracaju', 'SE', -10.9461, -37.0569],
];

/** Subcategorias de cada filial (quantidade por tipo). */
const BASE: [DeviceCategory, number][] = [
  ['Link', 1], ['Firewall', 1], ['Switch', 1], ['AccessPoint', 1], ['Printer', 2], ['IpPhone', 4],
  ['Desktop', 4], ['Tv', 1], ['Scale', 2], ['BarcodeReader', 3],
];
const HQ: [DeviceCategory, number][] = [
  ['Link', 2], ['Firewall', 1], ['Switch', 3], ['AccessPoint', 3], ['Printer', 4], ['IpPhone', 12],
  ['Desktop', 20], ['Server', 3], ['Tv', 2], ['Scale', 0], ['BarcodeReader', 0],
];

/** backup = operadora do link backup que segura a filial com este link (principal) fora → "Funcionando no backup (…)". */
type ItemSeed = { cat: DeviceCategory; name: string; sector?: string; ip: string; status: 'Down' | 'Degraded'; reason: string; min: number; gw?: boolean; crit?: boolean; provider?: string; backup?: string };

const PROBLEMS: Record<string, ItemSeed[]> = {
  'Filial Teresina': [{ cat: 'Link', name: 'Link Teresina', ip: '10.8.1.1', status: 'Down', reason: 'Sem resposta do link da operadora', min: 7, gw: true, crit: true }],
  'Filial Salvador': [{ cat: 'Link', name: 'Link Salvador', ip: '10.5.1.1', status: 'Degraded', reason: 'Link lento · perda 25% · 340 ms', min: 4, gw: true, crit: true }],
  'Filial Maceió': [
    { cat: 'IpPhone', name: 'Ramal 2060', sector: 'Financeiro', ip: '10.6.1.100', status: 'Down', reason: 'Travado ou IP alterado', min: 41 },
    { cat: 'Printer', name: 'Impressora RH', ip: '10.6.1.52', status: 'Degraded', reason: 'Papel atolado', min: 3 },
  ],
  'Filial Natal': [{ cat: 'Printer', name: 'Impressora Recepção', ip: '10.3.1.51', status: 'Down', reason: 'Desligada ou cabo solto', min: 23 }],
  'Filial Recife': [{ cat: 'Printer', name: 'Impressora Financeiro', ip: '10.2.1.50', status: 'Degraded', reason: 'Sem papel', min: 14 }],
  'Filial João Pessoa': [{ cat: 'Link', name: 'Link Principal', ip: '10.7.1.1', status: 'Down', reason: 'Sem resposta do link da operadora', min: 11, gw: true, crit: true, provider: 'Vivo', backup: 'Claro' }],
};

const MORE: Record<string, ItemSeed[]> = {
  'Filial Caruaru': [{ cat: 'Scale', name: 'Balança Açougue', ip: '10.28.1.70', status: 'Down', reason: 'Sem resposta ao ping', min: 12 }],
  'Filial Sobral': [{ cat: 'Desktop', name: 'PC Caixa 2', sector: 'Caixa', ip: '10.17.1.31', status: 'Down', reason: 'Sem resposta ao ping', min: 9 }],
  'Filial Mossoró': [{ cat: 'BarcodeReader', name: 'Leitor Caixa 3', ip: '10.20.1.83', status: 'Down', reason: 'Sem resposta', min: 33 }],
  'Filial Olinda': [{ cat: 'Tv', name: 'TV Ofertas', ip: '10.26.1.48', status: 'Down', reason: 'Desligada ou cabo solto', min: 61 }],
  'Filial Imperatriz': [{ cat: 'Link', name: 'Link Imperatriz', ip: '10.46.1.1', status: 'Down', reason: 'Sem resposta do link da operadora', min: 2, gw: true, crit: true }],
  'Filial Picos': [
    { cat: 'Printer', name: 'Impressora Caixa', ip: '10.44.1.50', status: 'Degraded', reason: 'Toner baixo (6%)', min: 120 },
    { cat: 'IpPhone', name: 'Ramal 4410', ip: '10.44.1.100', status: 'Down', reason: 'Sem resposta (ping e porta 5060)', min: 18 },
    { cat: 'AccessPoint', name: 'Wi-Fi Depósito', ip: '10.44.1.20', status: 'Down', reason: 'Sem resposta', min: 15 },
    { cat: 'Desktop', name: 'PC Gerência', ip: '10.44.1.33', status: 'Down', reason: 'Sem resposta', min: 5 },
  ],
  'Filial Lagarto': [{ cat: 'Switch', name: 'Switch Filial', ip: '10.33.1.2', status: 'Degraded', reason: 'Porta 12 com erros', min: 26 }],
  'Filial Crato': [{ cat: 'Printer', name: 'Impressora Depósito', ip: '10.18.1.51', status: 'Degraded', reason: 'Tampa aberta', min: 8 }],
};

const groupDefs = (): GroupDef[] =>
  (['Link', 'Firewall', 'Switch', 'AccessPoint', 'Printer', 'IpPhone', 'Desktop', 'Server', 'Tv', 'Scale', 'BarcodeReader'] as DeviceCategory[])
    .map((c) => ({ key: c, label: CATEGORY_LABELS[c], icon: CATEGORY_ICONS[c], custom: false }));

export function buildDemoSnapshot(agentMode: string | null = null, scenario: string | null = null): DashboardSnapshot {
  const allOk = scenario === 'ok';
  const online = agentMode !== 'off' && agentMode !== 'none';
  const catTotals = new Map<DeviceCategory, { total: number; up: number; problems: number; unreachable: number; items: ProblemView[] }>();
  const acc = (c: DeviceCategory) => {
    if (!catTotals.has(c)) catTotals.set(c, { total: 0, up: 0, problems: 0, unreachable: 0, items: [] });
    return catTotals.get(c)!;
  };

  const sites: SiteView[] = STORES.map(([name, city, state, lat, lon], idx) => {
    const id = `s-${idx}`;
    const isHq = idx === 0;
    const nodata = !allOk && name === 'Filial Petrolina';
    const seeds = allOk ? [] : PROBLEMS[name] ?? (scenario === 'muitos' ? MORE[name] : undefined) ?? [];
    // Com um backup no ar, o principal fora não derruba a filial (fica Atenção, "no backup").
    const backupSeed = seeds.find((s) => s.gw && s.status === 'Down' && s.backup);
    const linkDown = seeds.some((s) => s.gw && s.status === 'Down' && !s.backup);
    const items: SiteItemView[] = seeds.map((s, i) => ({
      deviceId: `${id}-d${i}`, name: s.name, sector: s.sector ?? null, ip: s.ip, groupKey: s.cat,
      status: s.status, reason: s.reason, since: minAgo(s.min), isCritical: !!s.crit, isGateway: !!s.gw,
    }));
    const groups: SiteGroupView[] = (isHq ? HQ : BASE).filter(([, n]) => n > 0).map(([cat, n]) => {
      const bad = seeds.filter((s) => s.cat === cat);
      const down = bad.some((b) => b.status === 'Down');
      let status: DeviceStatus;
      if (backupSeed && cat === 'Link') n += 1; // o link backup (no ar)
      let up = n - bad.length, problems = bad.length, unreachable = 0;
      if (!online || nodata) { status = 'Unknown'; up = 0; problems = 0; }
      else if (linkDown && cat !== 'Link') { status = 'Unreachable'; up = 0; unreachable = n; problems = 0; }
      else status = bad.length ? (down ? 'Down' : 'Degraded') : 'Up';
      const a = acc(cat);
      a.total += n; a.up += up; a.problems += problems; a.unreachable += unreachable;
      return { key: cat, total: n, up, problems, unreachable, status };
    });
    for (const it of items) {
      acc(it.groupKey as DeviceCategory).items.push({
        deviceId: it.deviceId, siteId: id, siteName: name, sector: it.sector, deviceName: it.name, ip: it.ip,
        status: it.status, reason: it.reason, since: it.since, isCritical: it.isCritical,
      });
    }
    const total = groups.reduce((a, g) => a + g.total, 0);
    const unreachable = groups.reduce((a, g) => a + g.unreachable, 0);
    const gw = seeds.find((s) => s.gw);
    return {
      id, name, city, state, lat, lon, isHq,
      status: !online || nodata ? 'Unknown' : linkDown ? 'LinkDown' : seeds.length ? 'Warning' : 'Ok',
      linkStatus: !online || nodata ? null : backupSeed ? 'Degraded' : gw ? gw.status : 'Up',
      linkLatencyMs: linkDown || nodata ? null : gw?.status === 'Degraded' ? 340 : 12 + (idx * 7) % 30,
      linkLossPercent: linkDown ? 100 : gw?.status === 'Degraded' ? 25 : 0,
      linkDownSince: linkDown ? minAgo(gw!.min) : null,
      total, up: groups.reduce((a, g) => a + g.up, 0), problems: items.length, unreachable,
      groups, items: online && !nodata ? items : [],
      links: backupSeed ? [
        { deviceId: `${id}-d${seeds.indexOf(backupSeed)}`, name: backupSeed.name, provider: backupSeed.provider ?? null, role: 'Primary', status: online ? 'Down' : 'Unknown' },
        { deviceId: `${id}-l2`, name: 'Link Backup', provider: backupSeed.backup ?? null, role: 'Backup', status: online ? 'Up' : 'Unknown' },
      ] : undefined,
      backupNote: backupSeed && online && !nodata ? `Funcionando no backup (${backupSeed.backup})` : null,
    };
  });

  const defs = groupDefs();
  const categories: CategoryView[] = defs.filter((d) => catTotals.has(d.key as DeviceCategory)).map((d) => {
    const t = catTotals.get(d.key as DeviceCategory)!;
    return { category: d.key as DeviceCategory, key: d.key, label: d.label, icon: d.icon, ...t, items: online ? t.items : [] };
  });

  const ev = (min: number, site: string, device: string, status: EventView['status'], reason: string | null, endedMinAgo?: number): EventView => ({
    at: minAgo(min), siteName: site, deviceName: device, status, reason,
    ended: endedMinAgo !== undefined, endedAt: endedMinAgo !== undefined ? minAgo(endedMinAgo) : null,
  });
  const recentEvents: EventView[] = allOk ? [ev(58, 'Filial Natal', 'Impressora Recepção', 'Down', 'Sem resposta', 50)] : [
    ev(4, 'Filial Salvador', 'Link Salvador', 'Degraded', 'Link lento · perda 25%'),
    ev(3, 'Filial Maceió', 'Impressora RH', 'Degraded', 'Papel atolado'),
    ev(7, 'Filial Teresina', 'Link Teresina', 'Down', 'Sem resposta'),
    ev(14, 'Filial Recife', 'Impressora Financeiro', 'Degraded', 'Sem papel'),
    ev(23, 'Filial Natal', 'Impressora Recepção', 'Down', 'Desligada ou cabo solto'),
    ev(41, 'Filial Maceió', 'Ramal 2060', 'Down', 'Travado ou IP alterado'),
    ev(31, 'Filial Aracaju', 'Link Aracaju', 'Down', 'Sem resposta', 19),
  ];

  const devices = sites.reduce((a, s) => a + s.total, 0);
  const problems = sites.reduce((a, s) => a + s.problems, 0);
  const unreachable = sites.reduce((a, s) => a + s.unreachable, 0);
  return {
    tenantName: 'Minha Empresa',
    generatedAt: new Date(Date.now() - 5000).toISOString(),
    agent: {
      anyAgent: agentMode !== 'none',
      online,
      lastSeen: agentMode === 'none' ? null : agentMode === 'off' ? minAgo(4) : minAgo(0),
    },
    totals: {
      devices, up: sites.reduce((a, s) => a + s.up, 0), problems, unreachable,
      sitesLinkDown: sites.filter((s) => s.status === 'LinkDown').length,
    },
    sites, categories, recentEvents, groups: defs,
    servers: !online ? [] : scenario === 'servidores' ? manyServers(sites) : demoServers(sites[0].id, sites[0].name, allOk),
  };
}

function demoServers(siteId: string, siteName: string, allOk: boolean): ServerView[] {
  const at = new Date().toISOString();
  const limits = { cpuPercent: 90, memoryPercent: 90, diskPercent: 90 };
  const srv = (deviceId: string, name: string, ip: string, status: ServerView['status'], reason: string | null,
    services: [string, number, boolean][], cpu: number, mem: number, disks: [string, number, number][], isCritical = false): ServerView => ({
    deviceId, name, ip, siteId, siteName, status, reason, since: minAgo(status === 'Up' ? 3000 : 9), isCritical,
    services: services.map(([n, port, up]) => ({ name: n, port, up, latencyMs: up ? 2 : null })),
    configuredServices: services.map(([n, port]) => `${n} (${port})`),
    resources: { cpuPercent: cpu, memoryPercent: mem, disks: disks.map(([dn, percent, totalGb]) => ({ name: dn, percent, totalGb })), at },
    limits,
  });
  return [
    allOk ? srv('srv-web', 'SRV-WEB', '10.1.1.13', 'Up', null, [['Web (HTTPS)', 443, true], ['Web (HTTP)', 80, true]], 8, 33, [['/', 22, 80]])
      : srv('srv-web', 'SRV-WEB', '10.1.1.13', 'Down', 'Serviço Web (HTTPS) (porta 443) não responde', [['Web (HTTPS)', 443, false], ['Web (HTTP)', 80, true]], 8, 33, [['/', 22, 80]]),
    allOk ? srv('srv-arq', 'SRV-ARQUIVOS', '10.1.1.12', 'Up', null, [['Compartilhamento de arquivos (SMB)', 445, true]], 18, 62, [['C:', 49, 128], ['E:', 71, 4000]])
      : srv('srv-arq', 'SRV-ARQUIVOS', '10.1.1.12', 'Degraded', 'Disco E: 93%', [['Compartilhamento de arquivos (SMB)', 445, true]], 18, 62, [['C:', 49, 128], ['E:', 93, 4000]]),
    srv('srv-ad', 'SRV-AD01', '10.1.1.11', 'Up', null, [['Active Directory (LDAP)', 389, true], ['DNS', 53, true]], 12, 54, [['C:', 41, 120]], true),
    srv('srv-erp', 'SRV-ERP', '10.1.1.14', 'Up', null, [['SQL Server', 1433, true], ['Área remota (RDP)', 3389, true]], 37, 81, [['C:', 58, 256], ['D:', 66, 1000]]),
  ];
}

/** 35 servidores: os 4 da matriz (2 com problema) + 1 sem acesso numa filial + 30 operando nas filiais. */
function manyServers(sites: SiteView[]): ServerView[] {
  const base = demoServers(sites[0].id, sites[0].name, false);
  const at = new Date().toISOString();
  const filiais = sites.slice(1).filter((s) => s.status !== 'Unknown');
  const unreach: ServerView = {
    deviceId: 'srv-the', name: 'SRV-TERESINA', ip: '10.8.1.10', siteId: filiais[0].id, siteName: 'Filial Teresina', status: 'Unreachable',
    reason: 'Sem acesso (link da filial fora)', since: new Date(Date.now() - 7 * 60000).toISOString(), isCritical: false,
    services: [], configuredServices: ['Área de trabalho remota (RDP) (3389)'], resources: null, limits: null,
  };
  const ok: ServerView[] = filiais.slice(1, 31).map((s, i) => ({
    deviceId: `srv-l${i}`, name: `SRV-${s.name.replace(/^Filial\s+/, '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toUpperCase().replace(/[^A-Z0-9]+/g, '-').slice(0, 14)}`,
    ip: `10.${20 + i}.1.10`, siteId: s.id, siteName: s.name, status: 'Up', reason: null, since: at, isCritical: false,
    services: [{ name: 'Área de trabalho remota (RDP)', port: 3389, up: true, latencyMs: 3 }], configuredServices: ['Área de trabalho remota (RDP) (3389)'],
    resources: { cpuPercent: 10 + (i * 7) % 50, memoryPercent: 30 + (i * 11) % 50, disks: [{ name: 'C:', percent: 30 + (i * 13) % 50, totalGb: 256 }], at },
    limits: { cpuPercent: 90, memoryPercent: 90, diskPercent: 90 },
  }));
  return [...base.filter((x) => x.status !== 'Up'), unreach, ...base.filter((x) => x.status === 'Up'), ...ok];
}

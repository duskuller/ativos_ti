// Varredura de rede: rótulos de portas, faixa sugerida e consulta periódica do andamento.
import { api, type DeviceDto, type ScanView, type SiteDto } from '../api';

/** Portas abertas mais comuns → o que costumam indicar. */
export const PORT_LABELS: Record<number, string> = {
  21: 'FTP', 22: 'SSH', 23: 'Telnet', 53: 'DNS', 80: 'web', 443: 'web seguro', 139: 'Windows', 445: 'Windows',
  161: 'SNMP', 515: 'impressão', 631: 'impressão', 9100: 'impressão', 5060: 'telefone', 5061: 'telefone',
  554: 'câmera', 8000: 'câmera', 37777: 'câmera', 3389: 'área remota', 5900: 'área remota', 8080: 'web', 8443: 'web seguro',
};
export const portLabel = (p: number) => (PORT_LABELS[p] ? `${p} · ${PORT_LABELS[p]}` : String(p));

/** Faixa sugerida para a filial: a /24 do IP do link principal (ex.: 10.2.1.1 → 10.2.1.0/24). */
export function suggestRange(site: SiteDto | undefined, devices: DeviceDto[]): string {
  if (!site) return '';
  const links = devices.filter((d) => d.siteId === site.id && d.isGateway);
  const gw = links.find((d) => d.linkRole !== 'Backup') ?? links[0] ?? devices.find((d) => d.siteId === site.id);
  const m = gw?.ip.match(/^(\d+)\.(\d+)\.(\d+)\.\d+$/);
  return m ? `${m[1]}.${m[2]}.${m[3]}.0/24` : '';
}

export const scanFinished = (s: ScanView) => s.status === 'Done' || s.status === 'Failed';

/** Consulta GET /api/scans/{id} a cada 2 s até terminar. Devolve uma função para parar. */
export function pollScan(id: string, onUpdate: (s: ScanView) => void, onError: (msg: string) => void): () => void {
  let stopped = false;
  let timer = 0;
  const tick = async () => {
    try {
      const s = await api.scans.get(id);
      if (stopped) return;
      onUpdate(s);
      if (scanFinished(s)) return;
    } catch (e) {
      if (stopped) return;
      onError(e instanceof Error ? e.message : String(e));
      return;
    }
    timer = window.setTimeout(tick, 2000);
  };
  timer = window.setTimeout(tick, 1200);
  return () => { stopped = true; window.clearTimeout(timer); };
}

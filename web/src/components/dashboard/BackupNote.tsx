// Notas do cartão da filial: "Funcionando no backup (Claro)" (texto pronto do servidor, em laranja) e
// "Em manutenção até 18:00" (janela de manutenção programada da filial, em azul) e
// "Link Vivo cheio · 94%" (aviso "link quase cheio" ativo, em vermelho) e
// "Wi-Fi: 107 aparelhos · AP-SALAO cheia" (antena acima do limite, ExtremeCloud IQ).
import type { SiteView } from '../../api/types';
import { maintenanceLabel } from '../../lib/maintenance';
import { Icon } from '../Icon';

export function BackupNote({ site, className }: { site: Pick<SiteView, 'backupNote' | 'maintenanceUntil'> & Partial<Pick<SiteView, 'links' | 'wifi'>>; className?: string }) {
  const cls = className ? ` ${className}` : '';
  return <>
    {site.maintenanceUntil && <div className={`maint-note${cls}`}><Icon name="wrench" size={14} /> {maintenanceLabel(site.maintenanceUntil)}</div>}
    {site.backupNote && <div className={`backup-note${cls}`}>{site.backupNote}</div>}
    {(site.links ?? []).filter((l) => l.trafficFull).map((l) => (
      <div key={l.deviceId} className={`full-note${cls}`}>
        <Icon name="activity" size={14} />
        <span>{l.provider ? `Link ${l.provider}` : l.name} cheio
          {Math.max(l.inPercent ?? 0, l.outPercent ?? 0) > 0 && ` · ${Math.max(l.inPercent ?? 0, l.outPercent ?? 0)}%`}</span>
      </div>
    ))}
    {site.wifi && site.wifi.fullAps.length > 0 && (
      <div className={`full-note wifi-note${cls}`}>
        <Icon name="wifi" size={14} />
        <span>{`Wi-Fi: ${site.wifi.clients} aparelhos · ${site.wifi.fullAps.slice(0, 2).join(', ')}`}
          {site.wifi.fullAps.length > 2 && ` +${site.wifi.fullAps.length - 2}`}{site.wifi.fullAps.length === 1 ? ' cheia' : ' cheias'}</span>
      </div>
    )}
  </>;
}

/** Selo pequeno "MANUTENÇÃO" ao lado de um equipamento em manutenção (dele ou da filial). */
export function MaintTag({ until }: { until?: string | null }) {
  if (!until) return null;
  return <span className="tag-maint" title={maintenanceLabel(until)}>MANUTENÇÃO</span>;
}

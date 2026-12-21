// Notas do cartão da filial: "Funcionando no backup (Claro)" (texto pronto do servidor, em laranja) e
// "Em manutenção até 18:00" (janela de manutenção programada da filial, em azul).
import type { SiteView } from '../../api/types';
import { maintenanceLabel } from '../../lib/maintenance';
import { Icon } from '../Icon';

export function BackupNote({ site, className }: { site: Pick<SiteView, 'backupNote' | 'maintenanceUntil'>; className?: string }) {
  const cls = className ? ` ${className}` : '';
  return <>
    {site.maintenanceUntil && <div className={`maint-note${cls}`}><Icon name="wrench" size={14} /> {maintenanceLabel(site.maintenanceUntil)}</div>}
    {site.backupNote && <div className={`backup-note${cls}`}>{site.backupNote}</div>}
  </>;
}

/** Selo pequeno "MANUTENÇÃO" ao lado de um equipamento em manutenção (dele ou da filial). */
export function MaintTag({ until }: { until?: string | null }) {
  if (!until) return null;
  return <span className="tag-maint" title={maintenanceLabel(until)}>MANUTENÇÃO</span>;
}

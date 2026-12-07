// Nota "Funcionando no backup (Claro)" do cartão da filial: texto pronto do servidor, em laranja.
import type { SiteView } from '../../api/types';

export function BackupNote({ site, className }: { site: Pick<SiteView, 'backupNote'>; className?: string }) {
  if (!site.backupNote) return null;
  return <div className={`backup-note${className ? ` ${className}` : ''}`}>{site.backupNote}</div>;
}

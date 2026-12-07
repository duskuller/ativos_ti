// Selo de status: cor + ícone + texto (acessível também para daltônicos).
import type { DeviceStatus } from '../api/types';
import { DEVICE_STATUS_LABELS, deviceTone } from '../lib/labels';
import { Icon, type IconName } from './Icon';

const ICONS: Record<DeviceStatus, IconName> = {
  Up: 'checkCircle',
  Degraded: 'alert',
  Down: 'xCircle',
  Unreachable: 'wifiOff',
  Unknown: 'minusCircle',
};

/** off = equipamento que pode ficar desligado (notebook): "Fora" aparece como "Desligado", em cinza. */
export function StatusBadge({ status, off }: { status: DeviceStatus; off?: boolean }) {
  if (off && status === 'Down') {
    return <span className="badge tone-unknown"><Icon name="minusCircle" size={14} />Desligado</span>;
  }
  return (
    <span className={`badge tone-${deviceTone(status)}`}>
      <Icon name={ICONS[status]} size={14} />
      {DEVICE_STATUS_LABELS[status]}
    </span>
  );
}

export function statusIcon(status: DeviceStatus): IconName {
  return ICONS[status];
}

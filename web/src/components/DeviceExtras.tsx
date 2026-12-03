// Detalhes extras de equipamentos: nobreak (energia/bateria) e sensor de temperatura.
import { useEffect, useState } from 'react';
import { api, type DeviceStatus, type PowerStatus, type SensorConfig } from '../api';
import { GroupIcon } from './Icon';

const fmtTemp = (c: number) => `${c.toLocaleString('pt-BR', { minimumFractionDigits: 1, maximumFractionDigits: 1 })} °C`;
const fmtDur = (secs: number) => {
  const m = Math.floor(secs / 60);
  return m < 1 ? `${secs} s` : m < 60 ? `${m} min` : `${Math.floor(m / 60)} h ${String(m % 60).padStart(2, '0')} min`;
};

/** Nobreak: "Na rede" (verde) ou "NA BATERIA" (vermelho), carga da bateria e autonomia. */
export function PowerWidget({ power }: { power: PowerStatus }) {
  const charge = power.chargePercent;
  const low = /baixa|esgotada|falha/i.test(power.batteryStatus);
  const chargeTone = charge == null ? 'none' : charge < 25 || low ? 'down' : charge < 50 ? 'warn' : 'ok';
  return (
    <div className={`power-widget${power.onBattery ? ' on-battery' : ''}`}>
      <div className="power-head">
        <span className="power-icon"><GroupIcon icon={power.onBattery ? 'battery' : 'plug'} size={18} /></span>
        <span className="power-state">{power.onBattery ? 'NA BATERIA' : 'Na rede'}</span>
        {power.onBattery && power.secondsOnBattery != null && <span className="power-since">há {fmtDur(power.secondsOnBattery)} · queda de energia</span>}
      </div>
      <div className={`power-bar tone-${chargeTone}`} role="meter" aria-label="Carga da bateria" aria-valuemin={0} aria-valuemax={100} aria-valuenow={charge ?? undefined}>
        <div className="power-fill" style={{ width: `${charge ?? 0}%` }} />
      </div>
      <div className="power-meta">
        <span><b>{charge == null ? '—' : `${charge}%`}</b> de bateria</span>
        {power.minutesRemaining != null && <span>autonomia <b>{power.minutesRemaining} min</b></span>}
        <span className={low ? 'down-text strong' : 'muted'}>Bateria: {power.batteryStatus || 'desconhecida'}</span>
      </div>
    </div>
  );
}

/** Sensor de temperatura: valor grande, termômetro e limites (busca os limites na configuração do sensor). */
export function TemperatureWidget({ deviceId, value, status, config }: { deviceId: string; value: number; status: DeviceStatus; config?: SensorConfig | null }) {
  const [cfg, setCfg] = useState<SensorConfig | null>(config ?? null);
  useEffect(() => {
    if (config !== undefined) { setCfg(config); return; }
    let alive = true;
    api.devices.sensor(deviceId).then((c) => alive && setCfg(c)).catch(() => undefined);
    return () => { alive = false; };
  }, [deviceId, config]);
  const tone = cfg
    ? (cfg.criticalAbove && value >= cfg.criticalAbove ? 'down' : cfg.warnAbove && value >= cfg.warnAbove ? 'warn' : 'ok')
    : status === 'Down' ? 'down' : status === 'Degraded' ? 'warn' : 'ok';
  return (
    <div className={`temp-widget tone-${tone}`}>
      <span className="temp-icon"><GroupIcon icon="thermometer" size={28} /></span>
      <div>
        <div className="temp-value">{fmtTemp(value)}</div>
        <div className="temp-state">{tone === 'down' ? 'Crítico' : tone === 'warn' ? 'Atenção' : 'Normal'}</div>
        {cfg && (cfg.warnAbove > 0 || cfg.criticalAbove > 0) && (
          <div className="temp-limits">
            {cfg.warnAbove > 0 && <span className="lim-warn">atenção ≥ {cfg.warnAbove} °C</span>}
            {cfg.warnAbove > 0 && cfg.criticalAbove > 0 && ' · '}
            {cfg.criticalAbove > 0 && <span className="lim-down">crítico ≥ {cfg.criticalAbove} °C</span>}
          </div>
        )}
      </div>
    </div>
  );
}

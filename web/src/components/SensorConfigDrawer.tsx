// Configurar nobreak (carga mínima) ou sensor de temperatura (OID, divisor e limites). GET/PUT /api/devices/{id}/sensor.
import { useEffect, useState } from 'react';
import { api, errorMessage, type SensorConfig } from '../api';
import { Icon } from './Icon';
import { Drawer, Field, Loading } from './ui';

const OID_EXAMPLES = [
  { label: 'APC NetBotz / Environmental Monitor (sonda 1)', oid: '1.3.6.1.4.1.318.1.1.10.2.3.2.1.4.1', divisor: 1 },
  { label: 'APC Smart-UPS (temperatura da bateria)', oid: '1.3.6.1.4.1.318.1.1.1.2.2.2.0', divisor: 1 },
];

export function SensorConfigDrawer({ deviceId, onClose, onSaved }: { deviceId: string; onClose: () => void; onSaved?: () => void }) {
  const [cfg, setCfg] = useState<SensorConfig | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [f, setF] = useState({ ups: '20', oid: '', divisor: '1', warn: '32', crit: '40' });
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    let alive = true;
    api.devices.sensor(deviceId).then((c) => {
      if (!alive) return;
      setCfg(c);
      setF({ ups: String(c.upsWarnBelowPercent ?? 0), oid: c.oid ?? '', divisor: String(c.divisor || 1), warn: String(c.warnAbove ?? ''), crit: String(c.criticalAbove ?? '') });
    }).catch((e) => alive && setLoadError(errorMessage(e)));
    return () => { alive = false; };
  }, [deviceId]);

  const set = (k: keyof typeof f, v: string) => { setF((x) => ({ ...x, [k]: v })); setError(null); setSaved(false); };
  const isUps = cfg?.category === 'Ups';

  async function save() {
    if (!cfg) return;
    const ups = Number(f.ups) || 0, divisor = Number(f.divisor) || 1, warn = Number(f.warn) || 0, crit = Number(f.crit) || 0;
    if (isUps && (ups < 0 || ups > 100)) return setError('Carga mínima: use de 0 a 100%.');
    if (!isUps) {
      if (f.oid.trim() && !/^\.?\d+(\.\d+)+$/.test(f.oid.trim())) return setError('OID inválido: use só números separados por ponto (ex.: 1.3.6.1.4.1.318.1.1.10.2.3.2.1.4.1).');
      if (warn && crit && crit <= warn) return setError('O limite crítico precisa ser maior que o de atenção.');
    }
    setSaving(true); setError(null);
    try {
      await api.devices.saveSensor(deviceId, {
        upsWarnBelowPercent: ups, oid: f.oid.trim() || null, divisor, warnAbove: isUps ? cfg.warnAbove : warn, criticalAbove: isUps ? cfg.criticalAbove : crit,
      });
      setSaved(true);
      onSaved?.();
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setSaving(false);
    }
  }

  const title = !cfg ? 'Configurar' : isUps ? `Configurar nobreak · ${cfg.name}` : `Configurar sensor · ${cfg.name}`;
  return (
    <Drawer title={title} onClose={onClose} error={error}
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>{saved ? 'Fechar' : 'Cancelar'}</button>
        <button className="btn btn-primary" onClick={save} disabled={saving || !cfg}>{saving ? 'Salvando…' : 'Salvar'}</button>
      </>}>
      {loadError && <div className="alert alert-down" role="alert"><Icon name="alert" size={16} /><span>{loadError}</span></div>}
      {!cfg && !loadError && <Loading />}
      {cfg && !cfg.snmpEnabled && (
        <div className="alert alert-warn" role="status"><Icon name="alert" size={16} />
          <span><b>SNMP desligado neste equipamento.</b> Ative em <b>Avançado → SNMP</b> no cadastro, senão o agente não consegue ler {isUps ? 'o nobreak' : 'a temperatura'}.</span></div>
      )}
      {saved && <div className="alert alert-ok" role="status"><Icon name="checkCircle" size={16} /><span>Salvo. O agente usa a nova configuração em até 30 s.</span></div>}
      {cfg && isUps && (
        <>
          <p className="muted" style={{ marginTop: 0 }}>
            O agente lê o nobreak por SNMP: <b>na bateria</b> (queda de energia) ou <b>bateria baixa</b> → <b>Fora</b> (aviso Crítico/Alto conforme o equipamento);
            carga abaixo do mínimo → <b>Atenção</b>.
          </p>
          <Field label="Carga mínima da bateria (%)" help="Abaixo disso, avisa como Atenção. 0 = não avisar.">
            <input type="number" min={0} max={100} value={f.ups} onChange={(e) => set('ups', e.target.value)} />
          </Field>
          <small className="help block-help"><Icon name="info" size={13} /> Precisa do SNMP ativo e de placa de rede no nobreak (padrão UPS-MIB; APC também).</small>
        </>
      )}
      {cfg && !isUps && (
        <>
          <p className="muted" style={{ marginTop: 0 }}>O agente lê o valor do OID por SNMP: acima de <b>atenção</b> → Atenção; acima de <b>crítico</b> → Fora (avisa).</p>
          <Field label="OID da temperatura" help="Endereço SNMP do valor. Veja o manual do equipamento ou use um dos exemplos.">
            <input className="mono" value={f.oid} onChange={(e) => set('oid', e.target.value)} placeholder="1.3.6.1.4.1.318.1.1.10.2.3.2.1.4.1" spellCheck={false} />
          </Field>
          <div className="svc-quick" style={{ margin: '-6px 0 14px' }}>
            {OID_EXAMPLES.map((x) => (
              <button key={x.oid} type="button" className="chip-btn" title={x.oid} onClick={() => { set('oid', x.oid); set('divisor', String(x.divisor)); }}>+ {x.label}</button>
            ))}
          </div>
          <Field label="Divisor" help="Se o equipamento envia 235 para 23,5 °C, use 10. Se envia 23, use 1.">
            <select value={f.divisor} onChange={(e) => set('divisor', e.target.value)}>
              <option value="1">1 (valor já em °C)</option>
              <option value="10">10 (235 → 23,5 °C)</option>
              <option value="100">100 (2350 → 23,5 °C)</option>
            </select>
          </Field>
          <div className="grid-2">
            <Field label="Atenção a partir de (°C)" help="Ex.: 32 para sala de servidores.">
              <input type="number" step="0.5" value={f.warn} onChange={(e) => set('warn', e.target.value)} />
            </Field>
            <Field label="Crítico a partir de (°C)" help="Ex.: 40. Gera aviso.">
              <input type="number" step="0.5" value={f.crit} onChange={(e) => set('crit', e.target.value)} />
            </Field>
          </div>
        </>
      )}
    </Drawer>
  );
}

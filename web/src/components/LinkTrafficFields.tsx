// Cadastro do link: de onde ler o tráfego (roteador/firewall com SNMP) e a porta ligada à operadora.
import { useEffect, useState } from 'react';
import { api, type DeviceDto, type NetInterface } from '../api';
import { CATEGORY_LABELS } from '../lib/labels';
import { formatMbps } from '../lib/traffic';
import { Icon } from './Icon';
import { Field } from './ui';

interface Props {
  /** O link sendo editado (null = cadastro novo). */
  device: DeviceDto | null;
  siteId: string;
  allDevices: DeviceDto[];
  /** SNMP marcado no próprio link (formulário). */
  selfSnmp: boolean;
  sourceId: string | null;
  port: string;
  onChange: (sourceId: string | null, port: string) => void;
}

const MANUAL = '__digitar__';

function describe(i: NetInterface) {
  const bits = [i.alias, i.speedMbps ? formatMbps(i.speedMbps) : null, i.up == null ? null : i.up ? 'conectada' : 'sem cabo'];
  return [i.name, bits.filter(Boolean).join(', ')].filter(Boolean).join(' — ');
}

export function LinkTrafficFields({ device, siteId, allDevices, selfSnmp, sourceId, port, onChange }: Props) {
  // Roteadores/firewalls da mesma filial primeiro; depois os outros equipamentos com SNMP.
  const candidates = allDevices
    .filter((d) => d.id !== device?.id && (d.snmpEnabled || d.category === 'Firewall' || d.category === 'Link'))
    .sort((a, b) => Number(b.siteId === siteId) - Number(a.siteId === siteId)
      || Number(b.category === 'Firewall') - Number(a.category === 'Firewall') || a.name.localeCompare(b.name, 'pt-BR'));
  const source = sourceId ? allDevices.find((d) => d.id === sourceId) ?? null : null;
  const lookupId = sourceId ?? device?.id ?? null;
  const [ifs, setIfs] = useState<NetInterface[] | null>(null);
  const [manual, setManual] = useState(false);

  useEffect(() => {
    let alive = true;
    setIfs(null);
    if (!lookupId) return;
    api.traffic.interfaces(lookupId).then((r) => { if (alive) setIfs(r.interfaces); }).catch(() => { if (alive) setIfs([]); });
    return () => { alive = false; };
  }, [lookupId]);

  const known = ifs && ifs.length > 0 && (!port || ifs.some((i) => i.name === port));
  const useSelect = !!ifs && ifs.length > 0 && !manual && known;
  const snmpOk = source ? source.snmpEnabled : selfSnmp;

  return (
    <div className="traffic-fields">
      <h4 className="subsection-title"><Icon name="activity" size={14} /> Velocidade usada (tráfego)</h4>
      <div className="grid-2">
        <Field label="Ler o tráfego em">
          <select value={sourceId ?? ''} onChange={(e) => { setManual(false); onChange(e.target.value || null, ''); }}>
            <option value="">Este próprio link</option>
            {candidates.map((d) => (
              <option key={d.id} value={d.id}>
                {d.name} · {CATEGORY_LABELS[d.category]}{d.siteId !== siteId ? ` (${d.siteName})` : ''}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Porta ligada à operadora" help={useSelect ? undefined : 'Nome da porta (ex.: wan1, port2, ether1, Gi0/1). Em branco = não mede.'}>
          {useSelect ? (
            <select value={port} onChange={(e) => {
              if (e.target.value === MANUAL) { setManual(true); return; }
              onChange(sourceId, e.target.value);
            }}>
              <option value="">— Não medir —</option>
              {ifs!.map((i) => <option key={i.index} value={i.name}>{describe(i)}</option>)}
              <option value={MANUAL}>Outra (digitar)…</option>
            </select>
          ) : (
            <input value={port} onChange={(e) => onChange(sourceId, e.target.value)} placeholder="Ex.: wan1" maxLength={80} spellCheck={false} />
          )}
        </Field>
      </div>
      {port.trim() && !snmpOk && (
        <small className="help block-help warn-text">
          <Icon name="alert" size={13} /> {source ? `Ative o SNMP em "${source.name}"` : 'Ative o SNMP deste link (em Avançado)'} para o agente ler o tráfego.
        </small>
      )}
      {ifs && ifs.length === 0 && lookupId && (
        <small className="help block-help">
          <Icon name="info" size={13} /> A lista de portas aparece em até 1 hora depois que o SNMP estiver ativo nesse equipamento (agente 1.1.18 ou mais novo).
        </small>
      )}
      <small className="help block-help">
        <Icon name="info" size={13} /> Avisa quando passar de 90% da velocidade contratada por 10 minutos.
      </small>
    </div>
  );
}

// Formulário de equipamento (drawer). Campos avançados ficam recolhidos.
import { useState } from 'react';
import { api, errorMessage, type CheckMethod, type DeviceCategory, type DeviceDto, type DeviceInput, type SiteDto } from '../api';
import { CATEGORY_LABELS, CATEGORY_ORDER, DEFAULT_TCP_PORT, METHOD_LABELS } from '../lib/labels';
import { Icon } from './Icon';
import { Check, Drawer, Field } from './ui';

interface Props {
  device: DeviceDto | null;
  sites: SiteDto[];
  allDevices: DeviceDto[];
  defaultSiteId?: string;
  onClose: () => void;
  onSaved: () => void;
}

const IPV4 = /^(25[0-5]|2[0-4]\d|1?\d?\d)(\.(25[0-5]|2[0-4]\d|1?\d?\d)){3}$/;

export function DeviceForm({ device, sites, allDevices, defaultSiteId, onClose, onSaved }: Props) {
  const [form, setForm] = useState<DeviceInput>(() => device ? {
    siteId: device.siteId, name: device.name, sector: device.sector ?? '', ip: device.ip, category: device.category,
    method: device.method, tcpPort: device.tcpPort, isCritical: device.isCritical, enabled: device.enabled,
    snmpEnabled: device.snmpEnabled, snmpCommunity: device.snmpCommunity ?? 'public', snmpVersion: device.snmpVersion || 2,
    uplinkSwitchId: device.uplinkSwitchId, uplinkPort: device.uplinkPort ?? '', isGateway: device.isGateway,
  } : {
    siteId: defaultSiteId ?? sites[0]?.id ?? '', name: '', sector: '', ip: '', category: 'Printer',
    method: 'Auto', tcpPort: DEFAULT_TCP_PORT.Printer ?? null, isCritical: false, enabled: true,
    snmpEnabled: false, snmpCommunity: 'public', snmpVersion: 2, uplinkSwitchId: null, uplinkPort: '', isGateway: false,
  });
  const [advanced, setAdvanced] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const set = <K extends keyof DeviceInput>(k: K, v: DeviceInput[K]) => setForm((f) => ({ ...f, [k]: v }));

  function setCategory(c: DeviceCategory) {
    setForm((f) => {
      // Troca a porta sugerida se o usuário ainda não tinha mudado a anterior.
      const prevDefault = DEFAULT_TCP_PORT[f.category] ?? null;
      const tcpPort = f.tcpPort == null || f.tcpPort === prevDefault ? DEFAULT_TCP_PORT[c] ?? null : f.tcpPort;
      return { ...f, category: c, tcpPort };
    });
  }

  const switches = allDevices.filter((d) => d.category === 'Switch' && d.siteId === form.siteId && d.id !== device?.id);

  async function save() {
    if (!form.siteId) return setError('Escolha a unidade.');
    if (!form.name.trim()) return setError('Informe o nome do equipamento.');
    if (!IPV4.test(form.ip.trim()) && !/^[a-z0-9.-]+$/i.test(form.ip.trim())) return setError('IP ou nome de host inválido.');
    if (form.method === 'Tcp' && !form.tcpPort) return setError('Informe a porta TCP.');
    setSaving(true);
    setError(null);
    const body: DeviceInput = {
      ...form,
      name: form.name.trim(),
      ip: form.ip.trim(),
      sector: form.sector?.trim() || null,
      tcpPort: form.tcpPort || null,
      snmpCommunity: form.snmpEnabled ? form.snmpCommunity?.trim() || 'public' : form.snmpCommunity?.trim() || null,
      uplinkSwitchId: form.uplinkSwitchId || null,
      uplinkPort: form.uplinkSwitchId ? form.uplinkPort?.trim() || null : null,
    };
    try {
      if (device) await api.devices.update(device.id, body);
      else await api.devices.create(body);
      onSaved();
    } catch (e) {
      setError(errorMessage(e));
      setSaving(false);
    }
  }

  return (
    <Drawer
      title={device ? `Editar ${device.name}` : 'Novo equipamento'}
      onClose={onClose}
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
        <button className="btn btn-primary" onClick={save} disabled={saving}>{saving ? 'Salvando…' : 'Salvar'}</button>
      </>}
    >
      <div className="grid-2">
        <Field label="Unidade">
          <select value={form.siteId} onChange={(e) => setForm((f) => ({ ...f, siteId: e.target.value, uplinkSwitchId: null }))}>
            {sites.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
          </select>
        </Field>
        <Field label="Categoria">
          <select value={form.category} onChange={(e) => setCategory(e.target.value as DeviceCategory)}>
            {CATEGORY_ORDER.map((c) => <option key={c} value={c}>{CATEGORY_LABELS[c]}</option>)}
          </select>
        </Field>
      </div>
      <Field label="Nome">
        <input value={form.name} onChange={(e) => set('name', e.target.value)} placeholder="Ex.: Impressora Financeiro" autoFocus />
      </Field>
      <div className="grid-2">
        <Field label="IP">
          <input className="mono" value={form.ip} onChange={(e) => set('ip', e.target.value)} placeholder="10.10.5.21" />
        </Field>
        <Field label="Setor">
          <input value={form.sector ?? ''} onChange={(e) => set('sector', e.target.value)} placeholder="Ex.: Financeiro" />
        </Field>
      </div>

      <div className="checks">
        <Check label="Crítico (gera aviso)" help="Avisa por e-mail/Teams quando cair e quando voltar." checked={form.isCritical} onChange={(v) => set('isCritical', v)} />
        <Check label="Porta de entrada da unidade" help="Link/roteador: se cair, a unidade fica LINK FORA." checked={form.isGateway} onChange={(v) => set('isGateway', v)} />
        <Check label="Ativo" help="Desmarque para pausar o monitoramento." checked={form.enabled} onChange={(v) => set('enabled', v)} />
      </div>

      <h3 className="section-title">Ligação no switch</h3>
      <div className="grid-2">
        <Field label="Ligado no switch">
          <select value={form.uplinkSwitchId ?? ''} onChange={(e) => set('uplinkSwitchId', e.target.value || null)}>
            <option value="">— Não informado —</option>
            {switches.map((s) => <option key={s.id} value={s.id}>{s.name} ({s.ip})</option>)}
          </select>
        </Field>
        <Field label="Porta">
          <input value={form.uplinkPort ?? ''} onChange={(e) => set('uplinkPort', e.target.value)} placeholder="12 ou Gi1/0/12" disabled={!form.uplinkSwitchId} />
        </Field>
      </div>
      <small className="help block-help">
        <Icon name="info" size={13} /> Com o switch e a porta, quando o equipamento não responder o NetMap consulta a porta (SNMP no switch):
        apagada ⇒ <b>desligado ou cabo desconectado</b>; acesa ⇒ <b>travado ou IP alterado</b>.
        {switches.length === 0 && ' Nenhum switch cadastrado nesta unidade.'}
      </small>

      <button type="button" className="collapsible" onClick={() => setAdvanced((a) => !a)} aria-expanded={advanced}>
        <Icon name={advanced ? 'chevronDown' : 'chevronRight'} size={16} /> Avançado
        <span className="muted"> — método de checagem e SNMP</span>
      </button>
      {advanced && (
        <div className="advanced">
          <div className="grid-2">
            <Field label="Método de checagem">
              <select value={form.method} onChange={(e) => set('method', e.target.value as CheckMethod)}>
                {(Object.keys(METHOD_LABELS) as CheckMethod[]).map((m) => <option key={m} value={m}>{METHOD_LABELS[m]}</option>)}
              </select>
            </Field>
            <Field label="Porta TCP" help={form.method === 'Icmp' ? 'Não usada no modo Ping.' : 'Usada se o ping falhar (Automático) ou sempre (Porta TCP).'}>
              <input
                type="number" min={1} max={65535} value={form.tcpPort ?? ''} disabled={form.method === 'Icmp'}
                onChange={(e) => set('tcpPort', e.target.value ? Number(e.target.value) : null)}
              />
            </Field>
          </div>
          <Check
            label="SNMP"
            help="Lê detalhes: impressoras (papel, toner, tampa), qualidade do link, portas do switch."
            checked={form.snmpEnabled}
            onChange={(v) => set('snmpEnabled', v)}
          />
          {form.snmpEnabled && (
            <div className="grid-2">
              <Field label="Community"><input value={form.snmpCommunity ?? ''} onChange={(e) => set('snmpCommunity', e.target.value)} placeholder="public" /></Field>
              <Field label="Versão">
                <select value={form.snmpVersion} onChange={(e) => set('snmpVersion', Number(e.target.value))}>
                  <option value={1}>v1</option>
                  <option value={2}>v2c</option>
                </select>
              </Field>
            </div>
          )}
        </div>
      )}

      {error && <div className="alert alert-down">{error}</div>}
    </Drawer>
  );
}

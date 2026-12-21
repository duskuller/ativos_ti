// Formulário de equipamento (drawer). Campos avançados ficam recolhidos.
import { useRef, useState } from 'react';
import { api, errorMessage, type CustomGroup, type CheckMethod, type DeviceCategory, type DeviceDto, type DeviceInput, type LinkRole, type SiteDto } from '../api';
import { CATEGORY_LABELS, CATEGORY_ORDER, DEFAULT_TCP_PORT, LINK_ROLE_LABELS, METHOD_LABELS } from '../lib/labels';
import { useAsync } from '../lib/useAsync';
import { Icon } from './Icon';
import { Link } from 'react-router-dom';
import { SensorConfigDrawer } from './SensorConfigDrawer';
import { LinkTrafficFields } from './LinkTrafficFields';
import { Check, Drawer, Field } from './ui';

interface Props {
  device: DeviceDto | null;
  sites: SiteDto[];
  allDevices: DeviceDto[];
  /** Grupos da empresa (Configurações → O que monitorar). */
  groups?: CustomGroup[];
  defaultSiteId?: string;
  /** Novo equipamento já com nome/IP (ex.: máquina do coletor sem cadastro). */
  prefill?: { name?: string; ip?: string };
  onClose: () => void;
  /** keepOpen = true quando foi "Salvar e cadastrar outro". */
  onSaved: (keepOpen: boolean) => void;
}

/** Valor do select de operadora que abre a criação rápida. */
const NEW_PROVIDER = '__nova__';
const MAX_CIRCUIT = 60, MIN_BANDWIDTH = 1, MAX_BANDWIDTH = 100000;

const IPV4 = /^(25[0-5]|2[0-4]\d|1?\d?\d)(\.(25[0-5]|2[0-4]\d|1?\d?\d)){3}$/;
// Nome de host precisa ter ao menos uma letra (senão "10.0.0.999" passaria como "nome").
const HOSTNAME = /^(?=.*[a-z])[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)*$/i;

/** Dica exibida conforme a categoria escolhida. */
const CATEGORY_HINT: Partial<Record<DeviceCategory, string>> = {
  Link: 'É um link da filial (principal ou backup)? Marque "Link da filial" e "Crítico" logo abaixo.',
  Firewall: 'Se for o roteador/firewall por onde a filial sai, marque "Link da filial".',
  Printer: 'Ative SNMP em "Avançado" para ver papel, toner e tampa aberta.',
  IpPhone: 'Ramais costumam não responder ping; o Ativos TI testa a porta 5060 quando o ping falha.',
};

export function DeviceForm({ device, sites, allDevices, groups = [], defaultSiteId, prefill, onClose, onSaved }: Props) {
  const [form, setForm] = useState<DeviceInput>(() => device ? {
    siteId: device.siteId, name: device.name, sector: device.sector ?? '', ip: device.ip, category: device.category,
    method: device.method, tcpPort: device.tcpPort, isCritical: device.isCritical, enabled: device.enabled,
    snmpEnabled: device.snmpEnabled, snmpCommunity: device.snmpCommunity ?? 'public', snmpVersion: device.snmpVersion || 2,
    uplinkSwitchId: device.uplinkSwitchId, uplinkPort: device.uplinkPort ?? '', isGateway: device.isGateway,
    groupId: device.groupId ?? null,
    linkProviderId: device.linkProviderId ?? null, linkRole: device.linkRole ?? 'Primary',
    circuitId: device.circuitId ?? '', bandwidthMbps: device.bandwidthMbps ?? null, mayBeOff: device.mayBeOff ?? false,
    serialNumber: device.serialNumber ?? '', warrantyUntil: device.warrantyUntil ?? '',
    trafficDeviceId: device.trafficDeviceId ?? null, trafficInterface: device.trafficInterface ?? '',
  } : {
    siteId: defaultSiteId ?? sites[0]?.id ?? '', name: prefill?.name ?? '', sector: '', ip: prefill?.ip ?? '', category: prefill ? 'Desktop' : 'Printer',
    method: 'Auto', tcpPort: prefill ? DEFAULT_TCP_PORT.Desktop ?? null : DEFAULT_TCP_PORT.Printer ?? null, isCritical: false, enabled: true,
    snmpEnabled: false, snmpCommunity: 'public', snmpVersion: 2, uplinkSwitchId: null, uplinkPort: '', isGateway: false,
    groupId: null, linkProviderId: null, linkRole: 'Primary', circuitId: '', bandwidthMbps: null, mayBeOff: false,
    serialNumber: '', warrantyUntil: '', trafficDeviceId: null, trafficInterface: '',
  });
  const providers = useAsync(() => api.providers.list());
  // Criação rápida de operadora (só com o nome), sem sair do formulário.
  const [newProvider, setNewProvider] = useState<string | null>(null);
  const [creatingProvider, setCreatingProvider] = useState(false);
  const [advanced, setAdvanced] = useState(false);
  const [sensorOpen, setSensorOpen] = useState(false);
  const [savedCount, setSavedCount] = useState(0);
  const nameRef = useRef<HTMLInputElement>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const set = <K extends keyof DeviceInput>(k: K, v: DeviceInput[K]) => { setForm((f) => ({ ...f, [k]: v })); setError(null); };

  function setCategory(c: DeviceCategory) {
    setForm((f) => {
      // Troca a porta sugerida se o usuário ainda não tinha mudado a anterior.
      const prevDefault = DEFAULT_TCP_PORT[f.category] ?? null;
      const tcpPort = f.tcpPort == null || f.tcpPort === prevDefault ? DEFAULT_TCP_PORT[c] ?? null : f.tcpPort;
      // Notebook vai para casa e é desligado: sugere "Pode ficar desligado" (no cadastro novo).
      const mayBeOff = !device && c !== f.category ? c === 'Notebook' : f.mayBeOff;
      return { ...f, category: c, tcpPort, mayBeOff };
    });
  }

  async function createProvider() {
    const name = newProvider?.trim();
    if (!name) return;
    setCreatingProvider(true);
    try {
      const p = await api.providers.create({ name });
      providers.setData((list) => [...(list ?? []), p].sort((a, b) => a.name.localeCompare(b.name, 'pt-BR')));
      set('linkProviderId', p.id);
      setNewProvider(null);
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setCreatingProvider(false);
    }
  }

  const switches = allDevices.filter((d) => d.category === 'Switch' && d.siteId === form.siteId && d.id !== device?.id);

  async function save(another = false) {
    const ip = form.ip.trim();
    if (!form.siteId) return setError('Escolha a filial.');
    if (!form.name.trim()) return setError('Informe o nome do equipamento (ex.: Impressora Financeiro).');
    if (!ip) return setError('Informe o IP do equipamento (ex.: 10.10.5.21).');
    if (!IPV4.test(ip) && !HOSTNAME.test(ip)) {
      return setError(/^[\d.]+$/.test(ip)
        ? `"${ip}" não é um IP válido: são 4 números de 0 a 255 separados por ponto (ex.: 10.10.5.21).`
        : `"${ip}" não é um IP nem um nome de host válido.`);
    }
    if (form.method === 'Tcp' && !form.tcpPort) return setError('Informe a porta TCP (em Avançado).');
    if (form.isGateway && form.bandwidthMbps != null
      && (!Number.isInteger(form.bandwidthMbps) || form.bandwidthMbps < MIN_BANDWIDTH || form.bandwidthMbps > MAX_BANDWIDTH)) {
      return setError('Velocidade entre 1 e 100000 Mb');
    }
    const dup = allDevices.find((d) => d.ip === ip && d.id !== device?.id);
    if (dup && !confirm(`Já existe um equipamento com o IP ${ip}: "${dup.name}" (${dup.siteName}). Cadastrar mesmo assim?`)) return;
    setSaving(true);
    setError(null);
    const body: DeviceInput = {
      ...form,
      name: form.name.trim(),
      ip,
      sector: form.sector?.trim() || null,
      tcpPort: form.tcpPort || null,
      snmpCommunity: form.snmpEnabled ? form.snmpCommunity?.trim() || 'public' : form.snmpCommunity?.trim() || null,
      uplinkSwitchId: form.uplinkSwitchId || null,
      uplinkPort: form.uplinkSwitchId ? form.uplinkPort?.trim() || null : null,
      groupId: form.groupId || null,
      // Os dados do link só valem com "Link da filial" marcado (o servidor também os apaga).
      linkProviderId: form.isGateway ? form.linkProviderId || null : null,
      linkRole: form.isGateway ? form.linkRole ?? 'Primary' : 'Primary',
      circuitId: form.isGateway ? form.circuitId?.trim() || null : null,
      bandwidthMbps: form.isGateway ? form.bandwidthMbps ?? null : null,
      trafficDeviceId: form.isGateway && form.trafficInterface?.trim() ? form.trafficDeviceId || null : null,
      trafficInterface: form.isGateway ? form.trafficInterface?.trim() ?? '' : '',
      serialNumber: form.serialNumber?.trim() ?? '',
      warrantyUntil: form.warrantyUntil ?? '',
    };
    try {
      if (device) await api.devices.update(device.id, body);
      else await api.devices.create(body);
      if (another) {
        // Mantém filial, categoria, setor e opções; limpa nome e IP para o próximo.
        setForm((f) => ({ ...f, name: '', ip: '', isGateway: false, circuitId: '', bandwidthMbps: null, serialNumber: '' }));
        setSavedCount((n) => n + 1);
        setSaving(false);
        onSaved(true);
        nameRef.current?.focus();
        return;
      }
      onSaved(false);
    } catch (e) {
      setError(errorMessage(e));
      setSaving(false);
    }
  }

  return (
    <Drawer
      title={device ? `Editar ${device.name}` : 'Novo equipamento'}
      onClose={onClose}
      error={error}
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>{savedCount > 0 ? 'Fechar' : 'Cancelar'}</button>
        {!device && (
          <button className="btn btn-secondary" onClick={() => save(true)} disabled={saving} title="Salva e deixa o formulário aberto, com a mesma filial e categoria">
            Salvar e cadastrar outro
          </button>
        )}
        <button className="btn btn-primary" onClick={() => save(false)} disabled={saving}>{saving ? 'Salvando…' : 'Salvar'}</button>
      </>}
    >
      {savedCount > 0 && (
        <div className="alert alert-ok" role="status">
          <Icon name="checkCircle" size={16} /> {savedCount === 1 ? '1 equipamento salvo' : `${savedCount} equipamentos salvos`}. Preencha o próximo.
        </div>
      )}
      <div className="grid-2">
        <Field label="Filial">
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
      {(
        <Field label="Grupo da empresa" help={groups.length > 0 ? 'Opcional. No painel, o equipamento aparece no grupo em vez do tipo.' : 'Nenhum grupo criado. Crie em Configurações → O que monitorar.'}>
          <select value={form.groupId ?? ''} onChange={(e) => set('groupId', e.target.value || null)} disabled={groups.length === 0}>
            <option value="">Nenhum</option>
            {groups.map((g) => <option key={g.id} value={g.id}>{g.name}{g.monitored ? '' : ' (não monitorado)'}</option>)}
          </select>
        </Field>
      )}
      {(form.category === 'Ups' || form.category === 'TemperatureSensor') && (
        <small className="help block-help">
          <Icon name={form.category === 'Ups' ? 'activity' : 'info'} size={13} />{' '}
          {form.category === 'Ups' ? 'Energia, bateria e autonomia por SNMP (UPS-MIB). ' : 'Temperatura por SNMP (OID do equipamento) com limites de atenção e crítico. '}
          {device
            ? <button type="button" className="btn-link small" onClick={() => setSensorOpen(true)}>{form.category === 'Ups' ? 'Configurar nobreak' : 'Configurar sensor'}</button>
            : 'Salve o equipamento e depois abra de novo para configurar.'}
          {!form.snmpEnabled && ' Ative o SNMP em Avançado.'}
        </small>
      )}
      {form.category === 'Storage' && (
        <small className="help block-help">
          <Icon name="server" size={13} /> Discos e serviços (SMB, iSCSI, web…):{' '}
          {device ? <Link to={`/servidores?config=${device.id}`}>Configurar serviços</Link> : 'salve e depois use "Configurar serviços".'}
        </small>
      )}
      {sensorOpen && device && <SensorConfigDrawer deviceId={device.id} onClose={() => setSensorOpen(false)} />}
      {form.category === 'Server' && (
        <small className="help block-help">
          <Icon name="server" size={13} /> Serviços (SQL Server, RDP, arquivos…) e CPU/memória/disco:{' '}
          {device ? <Link to={`/servidores?config=${device.id}`}>Configurar serviços</Link> : 'salve o servidor e depois use "Configurar serviços" em Servidores.'}
        </small>
      )}
      {CATEGORY_HINT[form.category] && !device && (
        <small className="help block-help"><Icon name="info" size={13} /> {CATEGORY_HINT[form.category]}</small>
      )}
      <Field label="Nome *">
        <input ref={nameRef} value={form.name} onChange={(e) => set('name', e.target.value)} placeholder="Ex.: Impressora Financeiro" autoFocus />
      </Field>
      <div className="grid-2">
        <Field label="IP *" help="Ex.: 10.10.5.21 (ou nome de host)">
          <input className="mono" value={form.ip} onChange={(e) => set('ip', e.target.value)} placeholder="Ex.: 10.10.5.21" autoComplete="off" spellCheck={false} />
        </Field>
        <Field label="Setor" help="Aparece no painel: Filial · Setor">
          <input value={form.sector ?? ''} onChange={(e) => set('sector', e.target.value)} placeholder="Ex.: Financeiro" />
        </Field>
      </div>

      <div className="checks">
        <Check label="Crítico (gera aviso)" help="Avisa por e-mail/Teams quando cair e quando voltar." checked={form.isCritical} onChange={(v) => set('isCritical', v)} />
        <Check label="Link da filial (porta de entrada)" help="Se todos os links da filial caírem, ela fica LINK FORA." checked={form.isGateway} onChange={(v) => set('isGateway', v)} />
        {!form.isGateway && (
          <Check label="Pode ficar desligado" help="Para notebooks e similares: desligado fica cinza na TV, sem aviso e sem incidente de SLA." checked={!!form.mayBeOff} onChange={(v) => set('mayBeOff', v)} />
        )}
        <Check label="Ativo" help="Desmarque para pausar o monitoramento." checked={form.enabled} onChange={(v) => set('enabled', v)} />
      </div>
      {form.isGateway && (
        <div className="link-fields">
          <div className="grid-2">
            <Field label="Operadora" help={providers.error ? 'Não foi possível carregar as operadoras.' : undefined}>
              <select
                value={newProvider != null ? NEW_PROVIDER : form.linkProviderId ?? ''}
                onChange={(e) => {
                  if (e.target.value === NEW_PROVIDER) { setNewProvider(''); return; }
                  setNewProvider(null);
                  set('linkProviderId', e.target.value || null);
                }}
              >
                <option value="">— Sem operadora —</option>
                {(providers.data ?? []).map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
                <option value={NEW_PROVIDER}>+ Nova operadora</option>
              </select>
            </Field>
            <Field label="Papel">
              <select value={form.linkRole ?? 'Primary'} onChange={(e) => set('linkRole', e.target.value as LinkRole)}>
                {(Object.keys(LINK_ROLE_LABELS) as LinkRole[]).map((r) => <option key={r} value={r}>{LINK_ROLE_LABELS[r]}</option>)}
              </select>
            </Field>
          </div>
          {newProvider != null && (
            <div className="input-row link-new-provider">
              <input
                value={newProvider} onChange={(e) => setNewProvider(e.target.value)} placeholder="Nome da nova operadora (ex.: Vivo)"
                maxLength={60} aria-label="Nome da nova operadora" autoFocus
                onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); void createProvider(); } }}
              />
              <button type="button" className="btn btn-primary btn-sm" onClick={createProvider} disabled={creatingProvider || !newProvider.trim()}>
                {creatingProvider ? 'Criando…' : 'Criar'}
              </button>
              <button type="button" className="btn btn-secondary btn-sm" onClick={() => setNewProvider(null)}>Cancelar</button>
            </div>
          )}
          <div className="grid-2">
            <Field label="Circuito" help="Designação do circuito na operadora.">
              <input value={form.circuitId ?? ''} onChange={(e) => set('circuitId', e.target.value)} placeholder="Ex.: ABC123" maxLength={MAX_CIRCUIT} />
            </Field>
            <Field label="Velocidade (Mb)">
              <input
                type="number" min={MIN_BANDWIDTH} max={MAX_BANDWIDTH} step={1} value={form.bandwidthMbps ?? ''} placeholder="Ex.: 200"
                onChange={(e) => set('bandwidthMbps', e.target.value ? Number(e.target.value) : null)}
              />
            </Field>
          </div>
          <LinkTrafficFields
            device={device} siteId={form.siteId} allDevices={allDevices} selfSnmp={form.snmpEnabled}
            sourceId={form.trafficDeviceId ?? null} port={form.trafficInterface ?? ''}
            onChange={(src, port) => setForm((f) => ({ ...f, trafficDeviceId: src, trafficInterface: port }))}
          />
          <small className="help block-help">
            <Icon name="info" size={13} /> Dados de suporte e contrato ficam em <Link to="/configuracoes/operadoras">Configurações → Operadoras</Link>.
          </small>
        </div>
      )}

      <h3 className="section-title">Garantia</h3>
      <div className="grid-2">
        <Field label="Número de série">
          <input value={form.serialNumber ?? ''} onChange={(e) => set('serialNumber', e.target.value)} maxLength={60} placeholder="Ex.: FOC1234X0YZ" spellCheck={false} />
        </Field>
        <Field label="Garantia até" help="Avisa com 60, 30 e 7 dias e no vencimento.">
          <input type="date" value={form.warrantyUntil ?? ''} onChange={(e) => set('warrantyUntil', e.target.value)} />
        </Field>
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
        <Icon name="info" size={13} /> Com o switch e a porta, quando o equipamento não responder o Ativos TI consulta a porta (SNMP no switch):
        apagada ⇒ <b>desligado ou cabo desconectado</b>; acesa ⇒ <b>travado ou IP alterado</b>.
        {switches.length === 0 && ' Nenhum switch cadastrado nesta filial.'}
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

    </Drawer>
  );
}

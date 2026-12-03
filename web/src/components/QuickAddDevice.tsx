// Equipamentos → "Adicionar por IP": filial + IP (+ nome e tipo opcionais). "Detectar automaticamente"
// pede ao agente para olhar o IP (POST /api/scans com um único IP) e sugere tipo e nome.
import { useEffect, useRef, useState } from 'react';
import { api, errorMessage, type DeviceCategory, type ScanHost, type SiteDto } from '../api';
import { CATEGORY_LABELS, CATEGORY_ORDER } from '../lib/labels';
import { pollScan } from '../lib/scan';
import { Icon } from './Icon';

const IPV4 = /^(25[0-5]|2[0-4]\d|1?\d?\d)(\.(25[0-5]|2[0-4]\d|1?\d?\d)){3}$/;
type Kind = DeviceCategory | 'auto';

export function QuickAddDevice({ sites, defaultSiteId, onAdded }: { sites: SiteDto[]; defaultSiteId?: string; onAdded: () => void }) {
  const [siteId, setSiteId] = useState(defaultSiteId || sites[0]?.id || '');
  const [ip, setIp] = useState('');
  const [name, setName] = useState('');
  const [kind, setKind] = useState<Kind>('auto');
  const [phase, setPhase] = useState<'idle' | 'detecting' | 'saving'>('idle');
  const [msg, setMsg] = useState<{ tone: 'ok' | 'warn' | 'down' | 'info'; text: string } | null>(null);
  const stop = useRef<() => void>();
  useEffect(() => () => stop.current?.(), []);
  useEffect(() => { if (defaultSiteId) setSiteId(defaultSiteId); }, [defaultSiteId]);

  async function create(category: DeviceCategory, deviceName: string) {
    setPhase('saving');
    try {
      const r = await api.devices.bulk(siteId, [{ ip: ip.trim(), name: deviceName || ip.trim(), category }]);
      if (r.created > 0) {
        setMsg({ tone: 'ok', text: `${deviceName || ip.trim()} (${ip.trim()}) adicionado como ${CATEGORY_LABELS[category]}. Para mudar o tipo, use o lápis na lista.` });
        setIp(''); setName(''); setKind('auto');
        onAdded();
      } else {
        setMsg({ tone: 'warn', text: 'IP já cadastrado nesta filial.' });
      }
    } catch (e) {
      setMsg({ tone: 'down', text: errorMessage(e) });
    } finally {
      setPhase('idle');
    }
  }

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setMsg(null);
    const target = ip.trim();
    if (!siteId) return setMsg({ tone: 'down', text: 'Escolha a filial.' });
    if (!IPV4.test(target)) return setMsg({ tone: 'down', text: 'Informe um IP válido (ex.: 10.2.1.50).' });
    if (kind !== 'auto') return create(kind, name.trim());

    setPhase('detecting');
    try {
      const scan = await api.scans.start(siteId, target);
      stop.current = pollScan(scan.id, (s) => {
        if (s.status === 'Failed') {
          setPhase('idle');
          setMsg({ tone: 'down', text: `${s.error ?? 'A detecção falhou.'} Escolha o tipo e clique em Adicionar.` });
        } else if (s.status === 'Done') {
          const h: ScanHost | undefined = s.hosts[0];
          setPhase('idle');
          if (!h) { setMsg({ tone: 'warn', text: 'Nenhuma resposta nesse IP — escolha o tipo e clique em Adicionar.' }); setKind('Other'); return; }
          if (h.existingName) { setMsg({ tone: 'warn', text: `IP já cadastrado nesta filial: ${h.existingName}.` }); return; }
          setKind(h.suggestedCategory);
          const n = name.trim() || h.suggestedName;
          setName(n);
          void create(h.suggestedCategory, n);
        }
      }, (err) => { setPhase('idle'); setMsg({ tone: 'down', text: err }); });
    } catch (ex) {
      // Ex.: "Nenhum agente online…" — deixa escolher o tipo à mão.
      setPhase('idle');
      setMsg({ tone: 'down', text: `${errorMessage(ex)} Escolha o tipo à mão e clique em Adicionar.` });
      setKind('Other');
    }
  }

  const busy = phase !== 'idle';
  return (
    <form className="quick-add" onSubmit={submit} noValidate aria-label="Adicionar equipamento por IP">
      <div className="quick-add-title"><Icon name="plus" size={15} /> Adicionar por IP</div>
      <div className="quick-add-row">
        <select value={siteId} onChange={(e) => setSiteId(e.target.value)} aria-label="Filial" disabled={busy}>
          {sites.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
        </select>
        <input className="mono qa-ip" value={ip} onChange={(e) => { setIp(e.target.value); setMsg(null); }} placeholder="IP (ex.: 10.2.1.50)" aria-label="IP" spellCheck={false} autoComplete="off" disabled={busy} />
        <input className="qa-name" value={name} onChange={(e) => setName(e.target.value)} placeholder="Nome (opcional)" aria-label="Nome (opcional)" disabled={busy} />
        <select value={kind} onChange={(e) => setKind(e.target.value as Kind)} aria-label="Tipo" disabled={busy}>
          <option value="auto">Detectar automaticamente</option>
          {CATEGORY_ORDER.map((c) => <option key={c} value={c}>{CATEGORY_LABELS[c]}</option>)}
        </select>
        <button className="btn btn-primary" disabled={busy}>
          {phase === 'detecting' ? <><Icon name="refresh" size={15} className="spin" /> Detectando…</>
            : phase === 'saving' ? 'Adicionando…' : 'Adicionar'}
        </button>
      </div>
      {msg && <div className={`quick-add-msg tone-text-${msg.tone === 'info' ? 'unknown' : msg.tone}`} role={msg.tone === 'down' ? 'alert' : 'status'}>{msg.text}</div>}
    </form>
  );
}

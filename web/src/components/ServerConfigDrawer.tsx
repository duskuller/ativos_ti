// Configurar um servidor: serviços (nome + porta) e monitoramento de CPU/memória/disco por SNMP.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type ServerConfig, type ServerServiceDef } from '../api';
import { Icon } from './Icon';
import { Drawer, Field, Loading, Switch } from './ui';

interface Row { name: string; port: string }

export function ServerConfigDrawer({ deviceId, onClose, onSaved }: { deviceId: string; onClose: () => void; onSaved: () => void }) {
  const [cfg, setCfg] = useState<ServerConfig | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [rows, setRows] = useState<Row[]>([]);
  const [monitor, setMonitor] = useState(false);
  const [limits, setLimits] = useState({ cpu: '90', mem: '90', disk: '90' });
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    let alive = true;
    api.servers.config(deviceId).then((c) => {
      if (!alive) return;
      setCfg(c);
      setRows(c.services.map((s) => ({ name: s.name, port: String(s.port) })));
      setMonitor(c.monitorResources);
      setLimits({ cpu: String(c.cpuLimit), mem: String(c.memoryLimit), disk: String(c.diskLimit) });
    }).catch((e) => alive && setLoadError(errorMessage(e)));
    return () => { alive = false; };
  }, [deviceId]);

  const setRow = (i: number, patch: Partial<Row>) => { setRows((r) => r.map((x, j) => (j === i ? { ...x, ...patch } : x))); setError(null); };
  const addRow = (s?: ServerServiceDef) => { setRows((r) => [...r, s ? { name: s.name, port: String(s.port) } : { name: '', port: '' }]); setError(null); };
  const usedPorts = new Set(rows.map((r) => Number(r.port)));

  async function save() {
    const services: ServerServiceDef[] = [];
    for (const r of rows) {
      if (!r.name.trim() && !r.port.trim()) continue;
      const port = Number(r.port);
      if (!r.name.trim()) return setError('Dê um nome a cada serviço (ex.: SQL Server).');
      if (!Number.isInteger(port) || port < 1 || port > 65535) return setError(`Porta inválida em "${r.name}": use um número de 1 a 65535.`);
      if (services.some((s) => s.port === port)) return setError(`A porta ${port} aparece duas vezes.`);
      services.push({ name: r.name.trim(), port });
    }
    if (services.length > 20) return setError('Use no máximo 20 serviços por servidor.');
    const lim = { cpu: Number(limits.cpu) || 0, mem: Number(limits.mem) || 0, disk: Number(limits.disk) || 0 };
    for (const [label, v] of [['CPU', lim.cpu], ['Memória', lim.mem], ['Disco', lim.disk]] as const) {
      if (v !== 0 && (v < 50 || v > 100)) return setError(`Limite de ${label}: use de 50 a 100% (ou 0 para não avisar).`);
    }
    setSaving(true); setError(null);
    try {
      await api.servers.saveConfig(deviceId, { services, monitorResources: monitor, cpuLimit: lim.cpu, memoryLimit: lim.mem, diskLimit: lim.disk });
      onSaved();
    } catch (e) {
      setError(errorMessage(e));
      setSaving(false);
    }
  }

  return (
    <Drawer
      title={cfg ? `Configurar ${cfg.name}` : 'Configurar servidor'} onClose={onClose} error={error} wide
      footer={<>
        <button className="btn btn-secondary" onClick={onClose}>Cancelar</button>
        <button className="btn btn-primary" onClick={save} disabled={saving || !cfg}>{saving ? 'Salvando…' : 'Salvar'}</button>
      </>}
    >
      {loadError && <div className="alert alert-down" role="alert"><Icon name="alert" size={16} /><span>{loadError}</span></div>}
      {!cfg && !loadError && <Loading />}
      {cfg && (
        <>
          <h3 className="section-title" style={{ marginTop: 0 }}>Serviços</h3>
          <p className="muted small" style={{ marginTop: -4 }}>
            O agente testa cada porta junto com o ping. Se o servidor responde mas um serviço não, ele fica <b>Fora</b> com o nome do serviço (ex.: "SQL Server não responde").
          </p>
          {rows.length === 0 && <p className="muted small">Nenhum serviço. Use os atalhos abaixo ou "Adicionar serviço".</p>}
          {rows.length > 0 && (
            <div className="svc-rows">
              <div className="svc-row svc-row-head" aria-hidden><span>Nome</span><span>Porta</span><span /></div>
              {rows.map((r, i) => (
                <div className="svc-row" key={i}>
                  <input value={r.name} onChange={(e) => setRow(i, { name: e.target.value })} placeholder="Ex.: SQL Server" aria-label={`Nome do serviço ${i + 1}`} maxLength={60} />
                  <input className="mono" type="number" min={1} max={65535} value={r.port} onChange={(e) => setRow(i, { port: e.target.value })} placeholder="1433" aria-label={`Porta do serviço ${i + 1}`} />
                  <button type="button" className="icon-btn danger" aria-label={`Remover ${r.name || `serviço ${i + 1}`}`} onClick={() => setRows((x) => x.filter((_, j) => j !== i))}><Icon name="trash" size={16} /></button>
                </div>
              ))}
            </div>
          )}
          <div className="svc-quick">
            <button type="button" className="btn btn-secondary btn-sm" onClick={() => addRow()} disabled={rows.length >= 20}><Icon name="plus" size={14} /> Adicionar serviço</button>
            {cfg.common.filter((c) => !usedPorts.has(c.port)).map((c) => (
              <button key={`${c.name}-${c.port}`} type="button" className="chip-btn" onClick={() => addRow(c)} disabled={rows.length >= 20}>+ {c.name} <span className="mono">{c.port}</span></button>
            ))}
          </div>

          <h3 className="section-title">CPU, memória e disco</h3>
          <div className="switch-row">
            <span><b>Monitorar CPU, memória e disco (SNMP)</b><small className="help">Avisa (Atenção) quando passar do limite. 0 = não avisar.</small></span>
            <Switch checked={monitor} onChange={setMonitor} label="Monitorar CPU, memória e disco (SNMP)" />
          </div>
          {monitor && !cfg.snmpEnabled && (
            <div className="alert alert-warn" role="status"><Icon name="alert" size={16} />
              <span>Ative o SNMP no cadastro do equipamento (<Link to={`/cadastro/equipamentos?q=${encodeURIComponent(cfg.name)}`}>Equipamentos</Link> → Avançado) — no Windows, instale o recurso <b>SNMP Service</b>; no Linux, o <b>net-snmp</b>.</span></div>
          )}
          <div className={`grid-3${monitor ? '' : ' is-disabled'}`}>
            <Field label="Limite de CPU (%)"><input type="number" min={0} max={100} value={limits.cpu} disabled={!monitor} onChange={(e) => { setLimits((l) => ({ ...l, cpu: e.target.value })); setError(null); }} /></Field>
            <Field label="Limite de memória (%)"><input type="number" min={0} max={100} value={limits.mem} disabled={!monitor} onChange={(e) => { setLimits((l) => ({ ...l, mem: e.target.value })); setError(null); }} /></Field>
            <Field label="Limite de disco (%)" help="Vale para cada disco."><input type="number" min={0} max={100} value={limits.disk} disabled={!monitor} onChange={(e) => { setLimits((l) => ({ ...l, disk: e.target.value })); setError(null); }} /></Field>
          </div>
        </>
      )}
    </Drawer>
  );
}

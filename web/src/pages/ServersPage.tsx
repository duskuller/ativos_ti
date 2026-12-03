// Servidores: serviços (portas) e uso de CPU/memória/disco de cada servidor, com acesso à configuração.
import { useMemo } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import type { ServerView } from '../api';
import { Icon } from '../components/Icon';
import { ResourceBars, ServiceChips, serverTone } from '../components/ServerBits';
import { ServerConfigDrawer } from '../components/ServerConfigDrawer';
import { StatusBadge } from '../components/StatusBadge';
import { EmptyState, Loading, PageHeader } from '../components/ui';
import { fmtAgo } from '../lib/format';
import { useDashboard } from '../lib/useDashboard';
import { useNow } from '../lib/useNow';

export function ServersPage() {
  const { snapshot, error } = useDashboard();
  const [params, setParams] = useSearchParams();
  const now = useNow(15000);
  const configId = params.get('config');
  const servers = useMemo(() => snapshot?.servers ?? [], [snapshot]);
  const problems = servers.filter((s) => s.status === 'Down' || s.status === 'Degraded').length;

  const openConfig = (id: string | null) => {
    const p = new URLSearchParams(params);
    if (id) p.set('config', id); else p.delete('config');
    setParams(p, { replace: true });
  };

  return (
    <div className="page">
      <PageHeader
        title="Servidores"
        subtitle={<>Serviços (portas) e uso de CPU, memória e disco. Aparecem aqui os equipamentos do tipo <b>Servidores</b> e os que têm serviços configurados.
          {servers.length > 0 && <> · <b>{servers.length}</b> {servers.length === 1 ? 'servidor' : 'servidores'}{problems > 0 && <>, <span className="down-text strong">{problems} com problema</span></>}</>}</>}
        actions={<Link className="btn btn-secondary" to="/cadastro/equipamentos?categoria=Server"><Icon name="server" size={16} /> Cadastro</Link>}
      />
      {error && !snapshot && <div className="alert alert-down" role="alert"><Icon name="alert" size={16} /><span>Não foi possível carregar: {error}</span></div>}
      {!snapshot && !error && <Loading />}
      {snapshot && servers.length === 0 && (
        <EmptyState icon="server" title="Nenhum servidor monitorado"
          action={<Link className="btn btn-primary" to="/cadastro/equipamentos?novo=1"><Icon name="plus" size={16} /> Cadastrar servidor</Link>}>
          Cadastre o servidor em <b>Equipamentos</b> com o tipo <b>Servidores</b>. Depois volte aqui para escolher os serviços (SQL Server, RDP, arquivos…) e ligar CPU, memória e disco.
        </EmptyState>
      )}
      {servers.length > 0 && (
        <div className="srv-page-grid">
          {servers.map((s) => <ServerPanel key={s.deviceId} s={s} now={now} onConfig={() => openConfig(s.deviceId)} />)}
        </div>
      )}
      {configId && <ServerConfigDrawer deviceId={configId} onClose={() => openConfig(null)} onSaved={() => openConfig(null)} />}
    </div>
  );
}

function ServerPanel({ s, now, onConfig }: { s: ServerView; now: number; onConfig: () => void }) {
  const tone = serverTone(s.status);
  return (
    <section className={`panel srv-panel ${tone}`} aria-label={`Servidor ${s.name}`}>
      <div className="srv-panel-head">
        <div className="minw0">
          <h2 className="srv-panel-name">{s.name}{s.isCritical && <span className="tag tag-critical">CRÍTICO</span>}</h2>
          <div className="muted small"><span className="mono">{s.ip}</span> · <Link to={`/unidades/${s.siteId}`}>{s.siteName}</Link></div>
        </div>
        <button className="btn btn-secondary btn-sm" onClick={onConfig}><Icon name="settings" size={15} /> Configurar</button>
      </div>
      <div className="device-card-status">
        <StatusBadge status={s.status} />
        {s.status !== 'Up' && s.since && <span className="muted small">{fmtAgo(s.since, now)}</span>}
      </div>
      {s.reason && s.status !== 'Up' && <div className={`srv-panel-reason tone-text-${tone === 'warn' ? 'warn' : tone === 'down' ? 'down' : 'unknown'}`}>{s.reason}</div>}
      <div className="srv-panel-block">
        <div className="srv-panel-label">Serviços</div>
        {s.services.length === 0 && s.configuredServices.length === 0
          ? <div className="muted small">Nenhum serviço configurado. <button className="btn-link small" onClick={onConfig}>Configurar</button></div>
          : <ServiceChips services={s.services} configured={s.configuredServices} serverDown={s.status === 'Down'} />}
      </div>
      <div className="srv-panel-block">
        <div className="srv-panel-label">CPU, memória e disco</div>
        {s.resources
          ? <ResourceBars resources={s.resources} limits={s.limits} allDisks />
          : <div className="muted small">{s.limits ? 'Aguardando a primeira leitura por SNMP…' : 'Não monitorado.'} {!s.limits && <button className="btn-link small" onClick={onConfig}>Ligar</button>}</div>}
      </div>
    </section>
  );
}

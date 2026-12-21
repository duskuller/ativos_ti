// Detalhe de uma filial: equipamentos agrupados por categoria, com detalhes SNMP.
import { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api, type DeviceDto } from '../api';
import { LinkTrafficChart } from '../components/LinkTrafficChart';
import { DeviceForm } from '../components/DeviceForm';
import { Icon } from '../components/Icon';
import { ResourceBars, ServiceChips } from '../components/ServerBits';
import { PowerWidget, TemperatureWidget } from '../components/DeviceExtras';
import { SensorConfigDrawer } from '../components/SensorConfigDrawer';
import { SiteWifiSection } from '../components/wifi/SiteWifiSection';
import { StatusBadge } from '../components/StatusBadge';
import { EmptyState, ErrorBox, Loading, PageHeader, PercentBar } from '../components/ui';
import { fmtAgo } from '../lib/format';
import { CATEGORY_LABELS, CATEGORY_ORDER, deviceTone, linkSummary, linkTag, providerLookup, sortLinks } from '../lib/labels';
import { useAsync } from '../lib/useAsync';
import { useNow } from '../lib/useNow';

export function SiteDetailPage() {
  const { id = '' } = useParams();
  const sites = useAsync(() => api.sites.list());
  const devices = useAsync(() => api.devices.list(id), [id]);
  const providers = useAsync(() => api.providers.list());
  const [editing, setEditing] = useState<DeviceDto | null>(null);
  const now = useNow(15000);

  // Atualiza os status a cada 15 s enquanto a tela está aberta.
  const { reload } = devices;
  useEffect(() => {
    const t = window.setInterval(() => void reload(), 15000);
    return () => window.clearInterval(t);
  }, [reload]);

  const site = sites.data?.find((s) => s.id === id);
  const list = devices.data ?? [];
  const up = list.filter((d) => d.status === 'Up').length;
  const problems = list.filter((d) => d.status === 'Down' || d.status === 'Degraded').length;
  const links = sortLinks(list.filter((d) => d.isGateway));
  const onAir = (d: DeviceDto) => d.status === 'Up' || d.status === 'Degraded';
  // Latência exibida: do primeiro link no ar (principal primeiro); sem nenhum no ar, do primeiro link.
  const gateway = links.find(onAir) ?? links[0];
  const providerName = providerLookup(providers.data);

  return (
    <div className="page">
      <Link to="/" className="back-link"><Icon name="arrowLeft" size={16} /> Painel</Link>
      <PageHeader
        title={site?.name ?? 'Filial'}
        subtitle={site ? <>{[site.city, site.state].filter(Boolean).join(' / ')}{site.isHeadquarters && <span className="tag tag-info">MATRIZ</span>}</> : undefined}
        actions={<Link className="btn btn-secondary" to={`/cadastro/equipamentos?unidade=${id}`}><Icon name="server" size={16} /> Gerenciar equipamentos</Link>}
      />

      {(sites.error || devices.error) && <ErrorBox error={(sites.error || devices.error)!} onRetry={devices.reload} />}
      {devices.loading && !devices.data && <Loading />}

      {devices.data && (
        <div className="stat-row">
          <div className="stat tone-ok"><b>{up}</b><span>operando</span></div>
          <div className={`stat ${problems ? 'tone-down' : ''}`}><b>{problems}</b><span>com problema</span></div>
          <div className="stat tone-unknown"><b>{list.filter((d) => d.status === 'Unreachable').length}</b><span>sem acesso</span></div>
          <div className={`stat tone-${deviceTone(gateway?.status)}`}>
            <b>{gateway?.latencyMs != null ? `${Math.round(gateway.latencyMs)} ms` : '—'}</b>
            <span>link {gateway ? `(${gateway.name})` : '— nenhum link marcado'}</span>
          </div>
        </div>
      )}

      {links.length > 0 && (
        <section className="panel">
          <h2 className="panel-title">Links da filial <span className="muted">· {links.filter(onAir).length}/{links.length} no ar</span></h2>
          {providers.error && <ErrorBox error={`Não foi possível carregar as operadoras: ${providers.error}`} onRetry={providers.reload} />}
          <ul className="link-list">
            {links.map((d) => (
              <li key={d.id}>
                <StatusBadge status={d.status} />
                <span className="link-name">{d.name}</span>
                <span className="link-meta">{linkSummary(d, providerName(d.linkProviderId))}</span>
                {d.latencyMs != null && onAir(d) && <span className="muted small">{Math.round(d.latencyMs)} ms</span>}
                {d.since && d.status !== 'Up' && <span className="muted small">{fmtAgo(d.since, now)}</span>}
                <button className="icon-btn" title="Editar" aria-label={`Editar ${d.name}`} onClick={() => setEditing(d)} style={{ marginLeft: 'auto' }}><Icon name="edit" size={15} /></button>
                {d.trafficInterface && <LinkTrafficChart deviceId={d.id} />}
              </li>
            ))}
          </ul>
        </section>
      )}

      {devices.data && list.length > 0 && <SiteWifiSection siteId={id} />}

      {devices.data && list.length === 0 && (
        <EmptyState icon="server" title="Nenhum equipamento nesta filial">
          <Link to={`/cadastro/equipamentos?unidade=${id}`}>Cadastrar equipamentos</Link>
        </EmptyState>
      )}

      {CATEGORY_ORDER.map((cat) => {
        const items = list.filter((d) => d.category === cat);
        if (items.length === 0) return null;
        return (
          <section key={cat} className="panel">
            <h2 className="panel-title">{CATEGORY_LABELS[cat]} <span className="muted">· {items.filter((d) => d.status === 'Up').length}/{items.length}</span></h2>
            <div className="device-cards">
              {items.sort((a, b) => a.name.localeCompare(b.name)).map((d) => (
                <DeviceCard key={d.id} d={d} now={now} onEdit={() => setEditing(d)} />
              ))}
            </div>
          </section>
        );
      })}

      {editing && sites.data && (
        <DeviceForm
          device={editing}
          sites={sites.data}
          allDevices={list}
          onClose={() => setEditing(null)}
          onSaved={(keepOpen) => { if (!keepOpen) setEditing(null); void devices.reload(); void providers.reload(); }}
        />
      )}
    </div>
  );
}

function DeviceCard({ d, now, onEdit }: { d: DeviceDto; now: number; onEdit: () => void }) {
  const tone = d.mayBeOff && d.status === 'Down' ? 'unknown' : deviceTone(d.status);
  return (
    <div className={`device-card tone-${tone}`}>
      <div className="device-card-head">
        <div>
          <div className="strong">{d.name}</div>
          <div className="muted small"><span className="mono">{d.ip}</span>{d.sector && ` · ${d.sector}`}</div>
        </div>
        <button className="icon-btn" title="Editar" onClick={onEdit}><Icon name="edit" size={15} /></button>
      </div>
      <div className="device-card-status">
        <StatusBadge status={d.status} off={d.mayBeOff} />
        {d.isCritical && <span className="tag tag-critical">CRÍTICO</span>}
        {d.isGateway && <span className="tag tag-info">{linkTag(d.linkRole)}</span>}
        {d.since && d.status !== 'Up' && <span className="muted small">{fmtAgo(d.since, now)}</span>}
      </div>
      {d.reason && <div className="device-reason">{d.reason}</div>}
      <div className="device-metrics muted small">
        {d.latencyMs != null && <span>Latência {Math.round(d.latencyMs)} ms</span>}
        {d.lossPercent != null && <span>Perda {Math.round(d.lossPercent)}%</span>}
      </div>
      {d.details?.portDiagnosis && (
        <div className="device-diag"><Icon name="info" size={13} /> {d.details.portDiagnosis}</div>
      )}
      {d.details?.printerAlerts && d.details.printerAlerts.length > 0 && (
        <ul className="printer-alerts">
          {d.details.printerAlerts.map((a, i) => <li key={i}><Icon name="alert" size={13} /> {a}</li>)}
        </ul>
      )}
      {d.details?.services && d.details.services.length > 0 && <ServiceChips services={d.details.services} />}
      {d.details?.resources && <div className="device-res"><ResourceBars resources={d.details.resources} limits={{ cpuPercent: 90, memoryPercent: 90, diskPercent: 90 }} allDisks /></div>}
      {d.details?.power && <PowerWidget power={d.details.power} />}
      {d.details?.temperatureC != null && <TemperatureWidget deviceId={d.id} value={d.details.temperatureC} status={d.status} />}
      {(d.category === 'Ups' || d.category === 'TemperatureSensor') && <SensorLink id={d.id} label={d.category === 'Ups' ? 'Configurar nobreak' : 'Configurar sensor'} />}
      {(d.category === 'Server' || d.category === 'Storage') && <Link className="small" to={`/servidores?config=${d.id}`}><Icon name="settings" size={12} /> Configurar serviços</Link>}
      {d.details?.supplies && d.details.supplies.length > 0 && (
        <div className="supplies">
          {d.details.supplies.map((s, i) => (
            <div key={i} className="supply">
              <span className="supply-name">{s.name}</span>
              <PercentBar percent={s.percent} />
              <span className="supply-pct">{s.percent == null ? '—' : `${Math.round(s.percent)}%`}</span>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}

function SensorLink({ id, label }: { id: string; label: string }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button type="button" className="btn-link small device-config-link" onClick={() => setOpen(true)}><Icon name="settings" size={12} /> {label}</button>
      {open && <SensorConfigDrawer deviceId={id} onClose={() => setOpen(false)} />}
    </>
  );
}

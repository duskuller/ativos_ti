// Servidores: chips de serviços, barras de CPU/Memória/Disco e o cartão compacto (painel/TV e página Servidores).
import type { DeviceStatus, DiskUsage, ResourceLimits, ResourceUsage, ServerView, ServiceStatus } from '../api/types';
import { DEVICE_STATUS_LABELS } from '../lib/labels';
import { Icon } from './Icon';

/** Disco mais cheio (é o que importa avisar). */
export function fullestDisk(disks: DiskUsage[] | null | undefined): DiskUsage | null {
  if (!disks || disks.length === 0) return null;
  return disks.reduce((a, b) => (b.percent > a.percent ? b : a));
}

/** Cor da barra: verde abaixo de (limite − 10), laranja até o limite, vermelho no limite ou acima. Limite 0 = não avisa. */
export function barTone(percent: number | null | undefined, limit: number | null | undefined): 'ok' | 'warn' | 'down' | 'none' {
  if (percent == null) return 'none';
  if (!limit) return 'ok';
  if (percent >= limit) return 'down';
  if (percent >= limit - 10) return 'warn';
  return 'ok';
}

export function ServiceChips({ services, configured, serverDown }: { services: ServiceStatus[]; configured?: string[]; serverDown?: boolean }) {
  if (services.length === 0) {
    if (!configured || configured.length === 0) return null;
    // Servidor fora: os serviços não puderam ser testados.
    return (
      <div className="svc-chips">
        {configured.map((c) => <span key={c} className="svc-chip off" title="Não testado (servidor sem resposta)">{c}</span>)}
        {serverDown && <span className="sr-only">Serviços não testados: o servidor não responde.</span>}
      </div>
    );
  }
  return (
    <div className="svc-chips">
      {services.map((s) => (
        <span key={`${s.name}-${s.port}`} className={`svc-chip ${s.up ? 'up' : 'down'}`} title={`${s.name} · porta ${s.port}${s.up ? (s.latencyMs != null ? ` · ${Math.round(s.latencyMs)} ms` : '') : ' · não responde'}`}>
          <Icon name={s.up ? 'check' : 'x'} strokeWidth={3} />{s.name}
          <span className="sr-only">{s.up ? ' respondendo' : ' fora'}</span>
        </span>
      ))}
    </div>
  );
}

function Bar({ label, value, limit, detail }: { label: string; value: number | null | undefined; limit?: number | null; detail?: string }) {
  const tone = barTone(value, limit);
  const pct = value == null ? 0 : Math.max(0, Math.min(100, value));
  const text = value == null ? '—' : `${Math.round(value)}%`;
  return (
    <div className={`res-bar tone-${tone}`} title={limit ? `${label}: ${text} (avisa em ${limit}%)` : `${label}: ${text}`}>
      <div className="res-head"><span className="res-label">{label}</span><span className="res-val">{detail ? `${detail} ${text}` : text}</span></div>
      <div className="res-track" role="meter" aria-label={label} aria-valuemin={0} aria-valuemax={100} aria-valuenow={value ?? undefined} aria-valuetext={detail ? `${detail} ${text}` : text}>
        <div className="res-fill" style={{ width: `${pct}%` }} />
        {limit ? <i className="res-limit" style={{ left: `${limit}%` }} aria-hidden /> : null}
      </div>
    </div>
  );
}

export function ResourceBars({ resources, limits, allDisks }: { resources: ResourceUsage | null; limits: ResourceLimits | null; allDisks?: boolean }) {
  if (!resources) return null;
  const disk = fullestDisk(resources.disks);
  const disks = allDisks ? [...(resources.disks ?? [])] : disk ? [disk] : [];
  return (
    <div className={`res-bars${allDisks ? ' all' : ''}`}>
      <Bar label="CPU" value={resources.cpuPercent} limit={limits?.cpuPercent} />
      <Bar label="Memória" value={resources.memoryPercent} limit={limits?.memoryPercent} />
      {disks.length === 0 ? <Bar label="Disco" value={null} /> : disks.map((d) => (
        <Bar key={d.name} label={allDisks ? `Disco ${d.name}` : 'Disco'} detail={allDisks ? (d.totalGb ? `${fmtGb(d.totalGb)} ·` : undefined) : d.name} value={d.percent} limit={limits?.diskPercent} />
      ))}
    </div>
  );
}

const fmtGb = (gb: number) => (gb >= 1000 ? `${(gb / 1000).toLocaleString('pt-BR', { maximumFractionDigits: 1 })} TB` : `${Math.round(gb)} GB`);

export const serverTone = (s: DeviceStatus) => (s === 'Down' ? 'down' : s === 'Degraded' ? 'warn' : s === 'Up' ? 'ok' : 'nodata');

/** Cartão compacto de um servidor (usado no painel/TV). */
export function ServerCard({ server }: { server: ServerView }) {
  const tone = serverTone(server.status);
  return (
    <article className={`srv-card ${tone}`} aria-label={`Servidor ${server.name}: ${DEVICE_STATUS_LABELS[server.status]}`}>
      <div className="srv-head">
        <span className={`srv-badge ${tone}`} aria-hidden>
          <Icon name={tone === 'down' ? 'octagonX' : tone === 'warn' ? 'triangle' : tone === 'ok' ? 'check' : 'minusCircle'} strokeWidth={2.4} />
        </span>
        <div className="minw0">
          <div className="srv-name">{server.name}</div>
          <div className="srv-site">{server.siteName}{tone !== 'ok' && server.reason ? <span className={`srv-reason ${tone}`}> · {server.reason}</span> : null}</div>
        </div>
      </div>
      <ServiceChips services={server.services} configured={server.configuredServices} serverDown={server.status === 'Down'} />
      <ResourceBars resources={server.resources} limits={server.limits} />
    </article>
  );
}

export function ServersSection({ servers }: { servers: ServerView[] }) {
  if (servers.length === 0) return null;
  // Com problema (ou sem acesso) = cartão completo; operando = bloco verde compacto (escala para dezenas de servidores).
  const bad = servers.filter((s) => s.status !== 'Up' && s.status !== 'Unknown');
  const ok = servers.filter((s) => s.status === 'Up' || s.status === 'Unknown');
  const okUp = ok.filter((s) => s.status === 'Up').length;
  return (
    <>
      <h2 className="section-h">
        Servidores <span className="count">{servers.length}</span>
        {bad.length > 0 && <span className="count-bad">· {bad.length} com problema</span>}
        {okUp > 0 && <span className="count-ok">· {okUp} operando</span>}
      </h2>
      {bad.length > 0 && (
        <section className="srv-grid" aria-label="Servidores com problema">
          {bad.map((s) => <ServerCard key={s.deviceId} server={s} />)}
        </section>
      )}
      {ok.length > 0 && (
        <section className="srv-mini-grid" aria-label="Servidores operando">
          {ok.map((s) => {
            const nodata = s.status !== 'Up';
            return (
              <div key={s.deviceId} className={`mini srv-mini${nodata ? ' nodata' : ''}`} title={`${s.name} · ${s.siteName}${nodata ? ' · sem dados' : ''}`}>
                <span className="ok-ic" aria-hidden>{!nodata && <Icon name="check" strokeWidth={3} />}</span>
                <span className="srv-mini-text">
                  <span className="mini-name">{s.name}</span>
                  <span className="srv-mini-site">{s.siteName.replace(/^Filial\s+/i, '')}</span>
                </span>
                {nodata && <span className="sr-only"> (sem dados)</span>}
              </div>
            );
          })}
        </section>
      )}
    </>
  );
}

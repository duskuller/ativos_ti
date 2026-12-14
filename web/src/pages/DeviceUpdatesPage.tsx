// SO e atualizações pendentes de um computador (dados do coletor instalado na máquina).
import { useMemo } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api, type DiskInfo, type PendingUpdate, type UpdateKind } from '../api';
import { ExportMenu } from '../components/ExportMenu';
import { Icon } from '../components/Icon';
import { EmptyState, ErrorBox, Loading, PageHeader } from '../components/ui';
import { exportSheets, yesNo, type Sheet } from '../lib/exportFile';
import { fmtAgo, fmtDateTime } from '../lib/format';
import { UPDATE_KIND_LABELS, UPDATE_KIND_ORDER, updatesCell } from '../lib/inventory';
import { useAsync } from '../lib/useAsync';
import { useNow } from '../lib/useNow';

type InventoryDetailData = Awaited<ReturnType<typeof api.devices.inventory>>['detail'];

export function DeviceUpdatesPage() {
  const { id = '' } = useParams();
  const now = useNow(60_000);
  const { data, error, loading, reload } = useAsync(() => api.devices.inventory(id), [id]);
  const notYet = error && /ainda não enviou/i.test(error);

  const groups = useMemo(() => {
    const by = new Map<UpdateKind, PendingUpdate[]>();
    for (const u of data?.detail.updates ?? []) by.set(u.kind, [...(by.get(u.kind) ?? []), u]);
    return UPDATE_KIND_ORDER.filter((k) => by.has(k)).map((k) => ({ kind: k, items: by.get(k)! }));
  }, [data]);

  const back = <Link to="/cadastro/equipamentos" className="btn btn-secondary"><Icon name="arrowLeft" size={15} /> Equipamentos</Link>;

  if (loading && !data) return <div className="page"><Loading /></div>;
  if (notYet || (error && !data)) {
    return (
      <div className="page">
        <PageHeader title="Atualizações pendentes" actions={back} />
        {notYet ? (
          <EmptyState icon="download" title="Este equipamento ainda não enviou dados"
            action={<Link to="/configuracoes/coletor" className="btn btn-primary"><Icon name="settings" size={15} /> Como instalar o coletor</Link>}>
            O SO e as atualizações aparecem depois que o <b>coletor</b> é instalado no computador e faz a primeira coleta
            (1x por dia e 15 minutos depois de ligar).
          </EmptyState>
        ) : <ErrorBox error={error!} onRetry={reload} />}
      </div>
    );
  }
  if (!data) return null;

  const s = data.summary;
  const d = data.detail;
  const cell = updatesCell(s, now);

  function sheets(): Sheet[] {
    const list: Sheet[] = [{
      name: 'Atualizações',
      headers: ['Grupo', 'Título', 'KB', 'Segurança', 'Severidade', 'Tamanho (MB)', 'Publicada em', 'Categorias'],
      rows: (d.updates).map((u) => [UPDATE_KIND_LABELS[u.kind], u.title, u.kb, yesNo(u.isSecurity), u.severity, u.sizeMb,
        u.releasedAt ? fmtDateTime(u.releasedAt) : null, u.categories]),
    }];
    if (d.disks?.length) list.push({ name: 'Discos', headers: ['Disco', 'Rótulo', 'Tamanho (GB)', 'Livre (GB)', '% usado'],
      rows: d.disks.map((k) => [k.drive, k.label, k.sizeGb, k.freeGb, usedPct(k)]) });
    if (d.apps) list.push({ name: 'Programas', headers: ['Programa', 'ID', 'Versão instalada', 'Versão disponível'],
      rows: d.apps.map((a) => [a.name, a.id, a.currentVersion, a.availableVersion]) });
    return list;
  }
  const base = `atualizacoes-${data.hostname.toLowerCase()}`;

  return (
    <div className="page">
      <PageHeader
        title={`Atualizações · ${data.deviceName ?? data.hostname}`}
        subtitle={<>{data.siteName && <>{data.siteName} · </>}<span className="mono">{data.hostname}{data.domain ? `.${data.domain}` : ''}</span>{data.ips.length > 0 && <> · {data.ips.join(', ')}</>}</>}
        actions={<>
          <ExportMenu options={[
            { label: 'Excel (.xlsx)', hint: 'Atualizações e programas (uma aba cada)', run: () => exportSheets(base, sheets(), 'xlsx') },
            { label: 'CSV — Atualizações', run: () => exportSheets(base, [sheets()[0]], 'csv') },
          ]} />
          {back}
        </>}
      />

      {s.stale && (
        <div className="alert alert-warn" role="status"><Icon name="alert" size={16} />
          Dados de {fmtAgo(s.collectedAt, now)} (mais de 3 dias). O coletor pode ter parado ou a máquina está desligada — a lista abaixo pode estar desatualizada.
        </div>
      )}
      {d.errors && d.errors.length > 0 && (
        <div className="alert alert-warn" role="status"><Icon name="info" size={16} />
          <span>Parte da coleta falhou: {d.errors.join(' · ')}</span>
        </div>
      )}

      <div className="updates-kpis">
        <div className="panel kpi-box">
          <div className="kpi-label">Sistema operacional</div>
          <div className="kpi-value small-value">{s.os ?? '—'}</div>
          <div className="muted small">{[s.osBuild, d.os?.architecture].filter(Boolean).join(' · ')}</div>
        </div>
        <div className="panel kpi-box">
          <div className="kpi-label">Pendentes</div>
          <div className={`kpi-value tone-text-${cell.tone}`}>{s.pending}</div>
          <div className="muted small">{s.security > 0 ? <b className="tone-text-down">{s.security} de segurança</b> : 'nenhuma de segurança'}</div>
        </div>
        <div className="panel kpi-box">
          <div className="kpi-label">Última coleta</div>
          <div className="kpi-value small-value">{fmtAgo(s.collectedAt, now)}</div>
          <div className="muted small">{fmtDateTime(s.collectedAt)}{data.collectorVersion && ` · coletor ${data.collectorVersion}`}</div>
        </div>
        <div className="panel kpi-box">
          <div className="kpi-label">Reinício</div>
          <div className={`kpi-value small-value ${s.rebootPending ? 'tone-text-warn' : ''}`}>{s.rebootPending ? 'Pendente' : 'Não precisa'}</div>
          <div className="muted small">
            {d.os?.lastBootAt && <>Ligado {fmtAgo(d.os.lastBootAt, now)}</>}
            {d.lastUpdateInstalledAt && <> · última instalação {fmtAgo(d.lastUpdateInstalledAt, now)}</>}
          </div>
        </div>
      </div>

      {(d.hardware || d.disks || d.security) && <MachinePanel d={d} />}

      <div className="panel updates-card">
        <h3 className="section-title">Windows, Office e drivers</h3>
        {groups.length === 0 ? (
          <EmptyState icon="checkCircle" title="Nenhuma atualização pendente no Windows Update" />
        ) : groups.map((g) => (
          <div key={g.kind} className="updates-group">
            <h4>{UPDATE_KIND_LABELS[g.kind]} <span className="muted">· {g.items.length}</span></h4>
            <div className="table-scroll">
              <table className="table cards-sm updates-table">
                <thead><tr><th>Atualização</th><th>KB</th><th className="num">Tamanho</th><th>Publicada</th></tr></thead>
                <tbody>
                  {g.items.map((u, i) => (
                    <tr key={`${u.kb ?? ''}-${i}`}>
                      <td>{u.title}{u.isSecurity && g.kind !== 'Security' && <span className="tag tag-critical">SEGURANÇA</span>}</td>
                      <td data-label="KB" className="mono">{u.kb ?? '—'}</td>
                      <td data-label="Tamanho" className="num">{u.sizeMb != null ? `${u.sizeMb.toLocaleString('pt-BR')} MB` : '—'}</td>
                      <td data-label="Publicada">{u.releasedAt ? new Date(u.releasedAt).toLocaleDateString('pt-BR') : '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        ))}
        {d.officeVersion && (
          <p className="muted small updates-note">
            <Icon name="info" size={13} /> Office (Microsoft 365, "Clique para Executar") versão <b>{d.officeVersion}</b>{d.officeChannel && <> · {d.officeChannel}</>}.
            Ele se atualiza sozinho; as atualizações dele não aparecem no Windows Update.
          </p>
        )}
      </div>

      <div className="panel updates-card">
        <h3 className="section-title">Programas</h3>
        {d.apps == null ? (
          <p className="muted">Não verificado: o <b>winget</b> (Instalador de Aplicativo da Microsoft) não está disponível nesta máquina.</p>
        ) : d.apps.length === 0 ? (
          <EmptyState icon="checkCircle" title="Nenhum programa com versão nova" />
        ) : (
          <div className="table-scroll">
            <table className="table cards-sm">
              <thead><tr><th>Programa</th><th>Instalada</th><th>Disponível</th></tr></thead>
              <tbody>
                {d.apps.map((a, i) => (
                  <tr key={`${a.id ?? a.name}-${i}`}>
                    <td>{a.name}{a.id && <div className="muted small mono">{a.id}</div>}</td>
                    <td data-label="Instalada" className="mono">{a.currentVersion ?? '—'}</td>
                    <td data-label="Disponível" className="mono strong">{a.availableVersion ?? '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
}

function usedPct(k: DiskInfo) {
  return k.sizeGb && k.freeGb != null ? Math.round((k.sizeGb - k.freeGb) / k.sizeGb * 100) : null;
}
const gb = (v: number | null | undefined) => v == null ? '—' : `${v.toLocaleString('pt-BR', { maximumFractionDigits: v < 10 ? 1 : 0 })} GB`;

function Flag({ ok, yes, no }: { ok: boolean | null | undefined; yes: string; no: string }) {
  if (ok == null) return <span className="muted">Não informado</span>;
  return ok ? <span className="tone-text-ok">{yes}</span> : <span className="tone-text-down strong">{no}</span>;
}

/** Ficha do computador: hardware, discos e proteção (coletor 1.2.0+). */
function MachinePanel({ d }: { d: InventoryDetailData }) {
  const h = d.hardware; const sec = d.security;
  const sigOld = sec?.signaturesUpToDate === false
    || (sec?.signaturesUpdatedAt != null && Date.now() - new Date(sec.signaturesUpdatedAt).getTime() > 3 * 86_400_000);
  return (
    <div className="machine-grid">
      <div className="panel updates-card">
        <h3 className="section-title">Hardware</h3>
        {h ? (
          <dl className="machine-dl">
            <dt>Fabricante / modelo</dt><dd>{[h.manufacturer, h.model].filter(Boolean).join(' ') || '—'}</dd>
            <dt>Nº de série</dt><dd className="mono">{h.serialNumber ?? '—'}</dd>
            <dt>Processador</dt><dd>{h.cpu ?? '—'}</dd>
            <dt>Memória</dt><dd>{gb(h.memoryGb)}</dd>
            <dt>Windows instalado em</dt><dd>{h.osInstalledAt ? new Date(h.osInstalledAt).toLocaleDateString('pt-BR') : '—'}</dd>
            <dt>BIOS</dt><dd className="mono">{h.biosVersion ?? '—'}</dd>
          </dl>
        ) : <p className="muted">Disponível a partir do coletor 1.2.0.</p>}
      </div>
      <div className="panel updates-card">
        <h3 className="section-title">Discos</h3>
        {d.disks?.length ? d.disks.map((k) => {
          const u = usedPct(k) ?? 0;
          return (
            <div key={k.drive} className="machine-disk">
              <div><b>{k.drive}</b> {k.label && <span className="muted">{k.label}</span>}
                <span className={`right ${u >= 90 ? 'tone-text-down strong' : 'muted'}`}>{gb(k.freeGb)} livres de {gb(k.sizeGb)}</span></div>
              <div className="disk-bar wide"><span className={`tone-bg-${u >= 90 ? 'down' : u >= 80 ? 'warn' : 'ok'}`} style={{ width: `${u}%` }} /></div>
              <div className="small muted">{u}% usado{u >= 90 && <b className="tone-text-down"> · quase cheio</b>}</div>
            </div>
          );
        }) : <p className="muted">Disponível a partir do coletor 1.2.0.</p>}
      </div>
      <div className="panel updates-card">
        <h3 className="section-title">Proteção</h3>
        {sec ? (
          <dl className="machine-dl">
            <dt>Antivírus</dt><dd>{sec.antivirusName ?? '—'} · <Flag ok={sec.antivirusEnabled} yes="ligado" no="desligado" /></dd>
            <dt>Tempo real</dt><dd><Flag ok={sec.realTimeProtection} yes="Ligada" no="Desligada" /></dd>
            <dt>Vacinas</dt><dd>{sec.signaturesUpToDate == null && sec.signaturesUpdatedAt == null ? <span className="muted">Não informado</span>
              : sigOld ? <span className="tone-text-down strong">Desatualizadas</span> : <span className="tone-text-ok">Em dia</span>}
              {sec.signaturesUpdatedAt && <span className="muted small"> · {fmtDateTime(sec.signaturesUpdatedAt)}</span>}</dd>
            <dt>Firewall</dt><dd><Flag ok={sec.firewallEnabled} yes="Ligado" no={`Desligado${sec.firewallOffProfiles?.length ? ` (${sec.firewallOffProfiles.join(', ')})` : ''}`} /></dd>
            <dt>BitLocker</dt><dd><Flag ok={sec.bitLockerOn} yes="Ligado" no="Desligado" /></dd>
          </dl>
        ) : <p className="muted">Disponível a partir do coletor 1.2.0.</p>}
      </div>
    </div>
  );
}

// Visão "Completa": todas as filiais — com problema em cartões com subcategorias, as ok em blocos verdes.
import { BackupNote, MaintTag } from './BackupNote';
import type { DashboardSnapshot, GroupDef, SiteGroupView, SiteView } from '../../api/types';
import { GroupIcon, Icon } from '../Icon';
import { StoreName } from './StoreRename';
import { ServersSection } from '../ServerBits';
import { SlaBox } from './SlaBox';
import {
  cardSubtitle, fmtMinAgo, gatewayItem, isProblem, itemReason, itemTone, itemsOf, plural, siteTone,
} from './siteModel';

interface Props {
  snapshot: DashboardSnapshot;
  sites: SiteView[];
  groups: Map<string, GroupDef>;
  now: number;
}

const MAX_ITEMS = 4;

export function FullView({ snapshot, sites, groups, now }: Props) {
  const problems = sites.filter(isProblem);
  const rest = sites.filter((s) => !isProblem(s));
  const okCount = rest.filter((s) => s.status === 'Ok').length;
  return (
    <>
      {problems.length > 0 && (
        <>
          <h2 className="section-h">Com problema <span className="count">{problems.length}</span></h2>
          <section className="full-problems" aria-label="Filiais com problema">
            {problems.map((s) => <FullCard key={s.id} site={s} groups={groups} now={now} />)}
          </section>
        </>
      )}
      <SlaBox items={snapshot.sla} total={snapshot.slaOpenTotal} lateTotal={snapshot.slaOpenLate} now={now} generatedAt={snapshot.generatedAt} />
        <ServersSection servers={snapshot.servers ?? []} />
      {rest.length > 0 && (
        <>
          <h2 className="section-h">{okCount > 0 ? 'Operando normalmente' : 'Sem dados'} <span className="count">{okCount > 0 ? okCount : rest.length}</span></h2>
          <section className="mini-grid" aria-label="Filiais sem problema">
            {rest.map((s) => {
              const nodata = s.status !== 'Ok';
              return (
                <div key={s.id} className={`mini${nodata ? ' nodata' : ''}`} title={nodata ? 'Sem dados' : undefined}>
                  <span className="ok-ic" aria-hidden>{!nodata && <Icon name="check" strokeWidth={3} />}</span>
                  <StoreName id={s.id} name={s.name} short className="mini-name" compact />
                  {nodata && <span className="sr-only"> (sem dados)</span>}
                </div>
              );
            })}
          </section>
        </>
      )}
      <Legend groups={(snapshot.groups ?? []).filter((g) => sites.some((s) => (s.groups ?? []).some((x) => x.key === g.key)))} />
    </>
  );
}

function FullCard({ site, groups, now }: { site: SiteView; groups: Map<string, GroupDef>; now: number }) {
  const tone = siteTone(site);
  const items = itemsOf(site);
  const sgroups = site.groups ?? [];
  const cols = Math.min(Math.max(sgroups.length, 1), sgroups.length > 6 ? Math.ceil(sgroups.length / 2) : 6);
  const linkDown = site.status === 'LinkDown';
  const gw = gatewayItem(site) ?? items[0];
  return (
    <article className={`fcard ${linkDown ? 'down' : 'warn'}`}>
      <div className="fhead">
        <div className={`badge-sq sm ${tone === 'down' ? 'down' : 'warn'}`} role="img" aria-label={tone === 'down' ? 'Fora' : 'Atenção'}>
          <Icon name={tone === 'down' ? 'octagonX' : 'triangle'} strokeWidth={2.2} />
        </div>
        <div className="minw0">
          <StoreName id={site.id} name={site.name} className="fname" />
          <div className={`fsub ${tone === 'down' ? 'down' : 'warn'}`}>{cardSubtitle(site, now)}</div>
          <BackupNote site={site} className="sm" />
        </div>
      </div>
      {sgroups.length > 0 && (
        <div className="cats" style={{ gridTemplateColumns: `repeat(${cols}, minmax(0, 1fr))` }}>
          {sgroups.map((g) => <CatTile key={g.key} g={g} def={groups.get(g.key)} />)}
        </div>
      )}
      {linkDown && gw ? (
        <div className="fitems">
          <div className="fitem"><span className="sev down" aria-hidden />
            <span><b>{gw.name}</b> · <span className="why down">sem resposta</span> · {plural(site.unreachable, 'equipamento sem acesso', 'equipamentos sem acesso')}</span>
          </div>
        </div>
      ) : items.length > 0 && (
        <div className="fitems">
          {items.slice(0, MAX_ITEMS).map((i) => (
            <div className="fitem" key={i.deviceId}>
              <span className={`sev ${itemTone(i)}`} aria-hidden />
              <span>
                <b>{i.name}</b><MaintTag until={i.maintenanceUntil} /> · <span className={`why ${itemTone(i)}`}>{itemReason(i)}</span>{' '}
                <span className="t">· {fmtMinAgo(i.since, now)}</span>
              </span>
            </div>
          ))}
          {items.length > MAX_ITEMS && <div className="more">+{plural(items.length - MAX_ITEMS, 'item', 'itens')}</div>}
        </div>
      )}
    </article>
  );
}

function CatTile({ g, def }: { g: SiteGroupView; def?: GroupDef }) {
  const label = def?.label ?? g.key;
  const off = g.status === 'Unreachable' || g.status === 'Unknown';
  const cls = g.status === 'Down' ? 'down' : g.status === 'Degraded' ? 'warn' : off ? 'off' : '';
  const desc = off ? `${label}: sem acesso` : `${label}: ${g.up} de ${g.total} respondendo`;
  return (
    <div className={`cat ${cls}`} title={desc} role="img" aria-label={desc}>
      <GroupIcon icon={def?.icon} />
      <span className="cat-n" aria-hidden>{off ? '—' : <>{g.up}<small>/{g.total}</small></>}</span>
    </div>
  );
}

function Legend({ groups }: { groups: GroupDef[] }) {
  return (
    <div className="legend" aria-label="Legenda">
      {groups.map((g) => <span key={g.key}><GroupIcon icon={g.icon} />{g.label}</span>)}
      <span className="sep" aria-hidden />
      <span><i className="lg-ok" />Tudo respondendo</span>
      <span><i className="lg-warn" />Atenção</span>
      <span><i className="lg-down" />Fora</span>
      <span><i className="lg-off" />Sem acesso / sem dados</span>
    </div>
  );
}

// Visão "Destaques": manchete do problema mais grave → filiais que precisam de atenção → faixa das filiais ok.
import { BackupNote, MaintTag } from './BackupNote';
import type { DashboardSnapshot, GroupDef, SiteItemView, SiteView } from '../../api/types';
import { GroupIcon, Icon } from '../Icon';
import { StoreName } from './StoreRename';
import { ServersSection } from '../ServerBits';
import { SlaBox } from './SlaBox';
import {
  cardSubtitle, fmtMinAgo, fmtTimer, gatewayItem, isProblem, itemReason, itemTone, itemsOf, plural, siteTone,
} from './siteModel';

interface Props {
  snapshot: DashboardSnapshot;
  sites: SiteView[]; // já ordenadas (ordem estável)
  groups: Map<string, GroupDef>;
  now: number;
  monitoringOk: boolean;
}

export function HighlightsView({ snapshot, sites, groups, now, monitoringOk }: Props) {
  const problems = sites.filter(isProblem);
  // Filial em manutenção programada não vira manchete (aparece nos cartões, com a nota "Em manutenção").
  const linkDown = problems.filter((s) => s.status === 'LinkDown' && !s.maintenanceUntil);
  // Manchete: o link fora há mais tempo.
  const spot = linkDown.length
    ? [...linkDown].sort((a, b) => (a.linkDownSince ?? '9').localeCompare(b.linkDownSince ?? '9'))[0]
    : null;
  const attention = problems.filter((s) => s !== spot);
  const rest = sites.filter((s) => !isProblem(s));
  const okCount = rest.filter((s) => s.status === 'Ok').length;

  if (problems.length === 0 && monitoringOk && sites.length > 0) {
    const noData = rest.filter((s) => s.status !== 'Ok');
    return (
      <>
        <section className="allgood" role="status">
          <div>
            <div className="allgood-icon"><Icon name="check" strokeWidth={2.4} /></div>
            <h2>Tudo operando normalmente</h2>
            <p>{plural(snapshot.totals.up, 'equipamento respondendo', 'equipamentos respondendo')} · atualizado {fmtMinAgo(snapshot.generatedAt, now)}</p>
          </div>
        </section>
        <SlaBox items={snapshot.sla} total={snapshot.slaOpenTotal} lateTotal={snapshot.slaOpenLate} now={now} generatedAt={snapshot.generatedAt} />
        <ServersSection servers={snapshot.servers ?? []} />
        {noData.length > 0 && <OkBand title="Sem dados" count={noData.length} sites={noData} />}
      </>
    );
  }

  return (
    <>
      {spot && <Spotlight site={spot} now={now} />}
      {attention.length > 0 && (
        <>
          <h2 className="section-h">Precisam de atenção <span className="count">{attention.length}</span></h2>
          {/* Muitas filiais ao mesmo tempo (ex.: queda geral da operadora): cartões compactos, sem a lista de itens. */}
          <section className={`attention${attention.length > 10 ? ' compact' : ''}`} aria-label="Filiais que precisam de atenção">
            {attention.map((s) => <AttentionCard key={s.id} site={s} groups={groups} now={now} max={attention.length > 10 ? 0 : attention.length > 5 ? 2 : 3} />)}
          </section>
        </>
      )}
      <SlaBox items={snapshot.sla} total={snapshot.slaOpenTotal} lateTotal={snapshot.slaOpenLate} now={now} generatedAt={snapshot.generatedAt} />
        <ServersSection servers={snapshot.servers ?? []} />
      {rest.length > 0 && (okCount > 0
        ? <OkBand title="Operando normalmente" count={okCount} sites={rest} />
        : <OkBand title="Sem dados" count={rest.length} sites={rest} />)}
    </>
  );
}

function Spotlight({ site, now }: { site: SiteView; now: number }) {
  const gw = gatewayItem(site) ?? itemsOf(site)[0] ?? null;
  return (
    <section className="spotlight" aria-label="Problema mais grave">
      <div className="spot-icon pulse"><Icon name="octagonX" strokeWidth={2.2} /></div>
      <div className="spot-body">
        <div className="spot-kicker">Link fora</div>
        <StoreName id={site.id} name={site.name} className="spot-store" />
        <div className="spot-what">
          <b>{plural(site.unreachable, 'equipamento sem acesso', 'equipamentos sem acesso')}</b>
          {gw && <> · {gw.name} <span className="spot-ip">{gw.ip}</span></>}
        </div>
      </div>
      <div className="spot-timer">
        <div className="spot-timer-n">{fmtTimer(site.linkDownSince, now)}</div>
        <div className="spot-timer-l">fora do ar</div>
      </div>
    </section>
  );
}

function AttentionCard({ site, groups, now, max }: { site: SiteView; groups: Map<string, GroupDef>; now: number; max: number }) {
  const tone = siteTone(site) === 'down' ? 'down' : 'warn';
  const items = itemsOf(site);
  const shown = items.slice(0, max);
  return (
    <article className="store">
      <div className="store-head">
        <div className={`badge-sq ${tone}`} role="img" aria-label={tone === 'down' ? 'Fora' : 'Atenção'}>
          <Icon name={tone === 'down' ? 'octagonX' : 'triangle'} strokeWidth={2.2} />
        </div>
        <div className="minw0">
          <StoreName id={site.id} name={site.name} className="store-name" />
          <div className={`store-sub ${tone}`}>{cardSubtitle(site, now)}</div>
          <BackupNote site={site} />
        </div>
      </div>
      {max === 0 && site.status === 'LinkDown' && (
        <div className="store-line down"><b>{(gatewayItem(site) ?? items[0])?.name ?? 'Link'}</b> · sem resposta · {plural(site.unreachable, 'sem acesso', 'sem acesso')}</div>
      )}
      {max === 0 && items[0] && site.status !== 'LinkDown' && (
        <div className={`store-line ${itemTone(items[0])}`} title={`${items[0].name} · ${itemReason(items[0])}`}>
          <b>{items[0].name}</b> · {itemReason(items[0])}{items.length > 1 ? ` · +${items.length - 1}` : ''}
        </div>
      )}
      {shown.length > 0 && (
        <div className="items">
          {shown.map((i) => <ItemRow key={i.deviceId} item={i} group={groups.get(i.groupKey)} now={now} linkDown={site.status === 'LinkDown'} unreachable={site.unreachable} />)}
        </div>
      )}
      {max > 0 && items.length > max && <div className="more">+{plural(items.length - max, 'item', 'itens')}</div>}
    </article>
  );
}

function ItemRow({ item, group, now, linkDown, unreachable }: {
  item: SiteItemView; group?: GroupDef; now: number; linkDown: boolean; unreachable: number;
}) {
  const tone = itemTone(item);
  const why = linkDown && item.isGateway ? `Sem resposta · ${plural(unreachable, 'equipamento sem acesso', 'equipamentos sem acesso')}` : itemReason(item);
  return (
    <div className="item">
      <div className={`dev ${tone}`} title={group?.label}><GroupIcon icon={group?.icon} /></div>
      <div className="minw0">
        <div className="item-name">{item.name}{item.sector ? ` · ${item.sector}` : ''}<MaintTag until={item.maintenanceUntil} /></div>
        <div className={`item-why ${tone}`}>{why}</div>
        <div className="item-meta"><span className="item-ip">{item.ip}</span> · <span className="t">{fmtMinAgo(item.since, now)}</span></div>
      </div>
    </div>
  );
}

function OkBand({ title, count, sites }: { title: string; count: number; sites: SiteView[] }) {
  return (
    <div className="ok-wrap">
      <h2 className="section-h">{title} <span className="count">{count}</span></h2>
      <section className="ok-band" aria-label="Filiais sem problema">
        {sites.map((s) => {
          const nodata = s.status !== 'Ok';
          return (
            <div key={s.id} className={`chip${nodata ? ' nodata' : ''}`}>
              <span className="dot" aria-hidden />
              <StoreName id={s.id} name={s.name} suffix={nodata ? ' · sem dados' : undefined} className="chip-name" compact />
            </div>
          );
        })}
      </section>
    </div>
  );
}

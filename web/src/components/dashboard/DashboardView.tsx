// Painel (usado em "/" dentro do admin e em "/tv" em tela cheia) com três visões: Destaques | Completa | Mapa.
import { useEffect, useMemo, useState, type ReactNode } from 'react';
import type { DashboardSnapshot, SiteView } from '../../api/types';
import type { RealtimeState } from '../../realtime';
import { useNow } from '../../lib/useNow';
import { AgentBanner } from './AgentBanner';
import { TopBar, VIEWS, type DashView } from './DashboardHeader';
import { FullView } from './FullView';
import { HighlightsView } from './HighlightsView';
import { MapView } from './MapView';
import { RenameProvider, useRename } from './StoreRename';
import { groupIndex, isProblem, useStableOrder } from './siteModel';
import { Icon } from '../Icon';

interface Props {
  snapshot: DashboardSnapshot;
  connection: RealtimeState;
  tv: boolean;
  /** Admin: mostra o lápis para renomear lojas (nunca na TV). */
  canRename?: boolean;
  onSiteClick?: (site: SiteView) => void;
  siteLink?: (id: string) => string;
}

const VIEW_KEY = 'ativosti.painel.visao';
const isView = (v: string | null): v is DashView => VIEWS.some((x) => x.key === v);

function initialView(tv: boolean): DashView {
  if (tv) {
    const q = new URLSearchParams(window.location.search).get('visao');
    if (isView(q)) return q;
  }
  try {
    const saved = localStorage.getItem(VIEW_KEY);
    if (isView(saved)) return saved;
  } catch { /* navegador sem armazenamento */ }
  return 'destaques';
}

/** Escala do painel (rem) só enquanto ele está na tela: as telas de admin usam px e não mudam. */
function useRootScale(cls: string) {
  useEffect(() => {
    const el = document.documentElement;
    el.classList.add(cls);
    return () => el.classList.remove(cls);
  }, [cls]);
}

export function DashboardView({ snapshot, connection, tv, canRename = false, onSiteClick, siteLink }: Props) {
  const now = useNow(1000);
  const [view, setView] = useState<DashView>(() => initialView(tv));
  useRootScale(tv ? 'dash-scale-tv' : 'dash-scale-admin');

  function changeView(v: DashView) {
    setView(v);
    try { localStorage.setItem(VIEW_KEY, v); } catch { /* ignora */ }
    if (tv) {
      const url = new URL(window.location.href);
      url.searchParams.set('visao', v);
      window.history.replaceState(null, '', url);
    }
  }

  const siteNames = useMemo(() => Object.fromEntries(snapshot.sites.map((s) => [s.id, s.name])), [snapshot.sites]);

  return (
    <RenameProvider enabled={canRename && !tv} linkTo={tv ? undefined : siteLink} siteNames={siteNames}>
      <Inner snapshot={snapshot} connection={connection} tv={tv} view={view} onView={changeView} now={now} onSiteClick={onSiteClick} />
    </RenameProvider>
  );
}

function Inner({ snapshot, connection, tv, view, onView, now, onSiteClick }: {
  snapshot: DashboardSnapshot; connection: RealtimeState; tv: boolean; view: DashView;
  onView: (v: DashView) => void; now: number; onSiteClick?: (site: SiteView) => void;
}) {
  const { editingId } = useRename();
  // Ordem estável (o tempo de espera de 120 s é reavaliado a cada 15 s).
  const minuteTick = Math.floor(now / 15000);
  const sites = useStableOrder(snapshot.sites, minuteTick);
  const groups = useMemo(() => groupIndex(snapshot), [snapshot]);

  const total = snapshot.sites.length;
  const problems = snapshot.sites.filter(isProblem).length;
  const noData = snapshot.sites.filter((s) => s.status === 'Unknown').length;
  const monitoringOk = snapshot.agent.anyAgent && snapshot.agent.online;

  let headline: ReactNode;
  let calm = false;
  if (total === 0) {
    headline = 'Nenhuma loja cadastrada';
  } else if (!monitoringOk) {
    headline = <><em>Monitoramento parado</em></>;
  } else if (problems > 0) {
    headline = view === 'completa'
      ? <><em>{problems} de {total} {total === 1 ? 'loja' : 'lojas'}</em> com problema</>
      : problems === 1 ? <><em>1 loja</em> precisa de atenção</> : <><em>{problems} lojas</em> precisam de atenção</>;
  } else if (noData > 0) {
    calm = true;
    headline = <><em>{total - noData} de {total} lojas</em> operando</>;
  } else {
    calm = true;
    headline = total === 1 ? <>A <em>loja</em> está operando</> : <>Todas as <em>{total} lojas</em> operando</>;
  }

  const cls = `dash${tv ? ' tv' : ''} view-${view}${editingId ? ' is-editing' : ''}`;

  return (
    <div className={cls}>
      <TopBar
        tenantName={snapshot.tenantName} storeCount={total} headline={headline} calm={calm}
        view={view} onView={onView} connection={connection}
      />
      <AgentBanner agent={snapshot.agent} now={now} tv={tv} />
      {view === 'mapa' ? (
        <MapView snapshot={snapshot} now={minuteTick * 15000} tv={tv} onSiteClick={onSiteClick} />
      ) : total === 0 ? (
        <div className="allgood empty">
          <div>
            <div className="allgood-icon neutral"><Icon name="building" /></div>
            <h2>Nenhuma loja cadastrada ainda</h2>
            {!tv && <p>Cadastre em <b>Lojas</b> e <b>Equipamentos</b> no menu ao lado.</p>}
          </div>
        </div>
      ) : (
        <main className="dash-content">
          {view === 'destaques'
            ? <HighlightsView snapshot={snapshot} sites={sites} groups={groups} now={now} monitoringOk={monitoringOk} />
            : <FullView snapshot={snapshot} sites={sites} groups={groups} now={now} />}
        </main>
      )}
    </div>
  );
}

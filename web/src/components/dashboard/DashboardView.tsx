// Painel (usado em "/" dentro do admin e em "/tv" em tela cheia) com três visões: Destaques | Completa | Mapa.
import { useEffect, useLayoutEffect, useMemo, useState, type ReactNode } from 'react';
import type { DashboardSnapshot, SiteView } from '../../api/types';
import type { RealtimeState } from '../../realtime';
import { useNow } from '../../lib/useNow';
import { AgentBanner } from './AgentBanner';
import { TopBar, VIEWS, type DashView } from './DashboardHeader';
import { ThemeToggle } from '../ThemeToggle';
import { FullView } from './FullView';
import { HighlightsView } from './HighlightsView';
import { MapView } from './MapView';
import { WifiTvView } from '../wifi/WifiTvView';
import { RenameProvider, useRename } from './StoreRename';
import { groupIndex, isProblem, useStableOrder } from './siteModel';
import { Icon } from '../Icon';
import { useBranding } from '../../lib/branding';

interface Props {
  snapshot: DashboardSnapshot;
  connection: RealtimeState;
  tv: boolean;
  /** Admin: mostra o lápis para renomear filiais (nunca na TV). */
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
  useLayoutEffect(() => {
    const el = document.documentElement;
    el.classList.add(cls);
    return () => el.classList.remove(cls);
  }, [cls]);
}

/**
 * TV: se o conteúdo não couber na tela (muitas filiais com problema), reduz a escala (variável --fit no <html>)
 * até caber — a TV nunca precisa rolar. Recalcula a cada snapshot, troca de visão e redimensionamento.
 */
function useFitToScreen(enabled: boolean, deps: unknown[]) {
  const [resize, setResize] = useState(0);
  useEffect(() => {
    if (!enabled) return;
    const on = () => setResize((n) => n + 1);
    window.addEventListener('resize', on);
    return () => window.removeEventListener('resize', on);
  }, [enabled]);
  useLayoutEffect(() => {
    const root = document.documentElement;
    if (!enabled || window.innerWidth < 1000) { root.style.removeProperty('--fit'); return; }
    const fits = (f: number) => {
      root.style.setProperty('--fit', f.toFixed(3));
      return root.scrollHeight <= window.innerHeight;
    };
    if (fits(1)) return;
    // Busca binária: a maior escala (entre 55% e 100%) em que tudo cabe.
    let lo = 0.55, hi = 1;
    for (let i = 0; i < 7; i++) {
      const mid = (lo + hi) / 2;
      if (fits(mid)) lo = mid; else hi = mid;
    }
    fits(lo);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [enabled, resize, ...deps]);
  useEffect(() => () => { document.documentElement.style.removeProperty('--fit'); }, []);
}

export function DashboardView({ snapshot, connection, tv, canRename = false, onSiteClick, siteLink }: Props) {
  const now = useNow(1000);
  const [view, setView] = useState<DashView>(() => initialView(tv));

  function changeView(v: DashView) {
    setView(v);
    try { localStorage.setItem(VIEW_KEY, v); } catch { /* ignora */ }
    if (tv) {
      const url = new URL(window.location.href);
      url.searchParams.set('visao', v);
      window.history.replaceState(null, '', url);
    }
  }

  // Logotipo/nome podem mudar em Configurações: confere de novo quando o nome muda e a cada minuto.
  const { refresh: refreshBranding } = useBranding();
  useEffect(() => { void refreshBranding(); }, [snapshot.tenantName, refreshBranding]);
  useEffect(() => {
    const id = window.setInterval(() => void refreshBranding(), 60_000);
    return () => window.clearInterval(id);
  }, [refreshBranding]);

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
    headline = 'Nenhuma filial cadastrada';
  } else if (!monitoringOk) {
    headline = <><em>Monitoramento parado</em></>;
  } else if (problems > 0) {
    headline = view === 'completa'
      ? <><em>{problems} de {total} {total === 1 ? 'filial' : 'filiais'}</em> com problema</>
      : problems === 1 ? <><em>1 filial</em> precisa de atenção</> : <><em>{problems} filiais</em> precisam de atenção</>;
  } else if (noData > 0) {
    calm = true;
    headline = <><em>{total - noData} de {total} filiais</em> operando</>;
  } else {
    calm = true;
    headline = total === 1 ? <>A <em>filial</em> está operando</> : <>Todas as <em>{total} filiais</em> operando</>;
  }

  useRootScale(tv ? 'dash-scale-tv' : 'dash-scale-admin');
  useFitToScreen(tv && view !== 'mapa' && view !== 'wifi', [snapshot, view, editingId]);

  const cls = `dash${tv ? ' tv' : ''} view-${view}${editingId ? ' is-editing' : ''}`;

  return (
    <div className={cls}>
      <TopBar
        tenantName={snapshot.tenantName} storeCount={total} headline={headline} calm={calm}
        view={view} onView={onView} connection={connection}
        extra={tv ? <ThemeToggle /> : undefined} wifi={snapshot.hasWifiMap === true}
      />
      <AgentBanner agent={snapshot.agent} now={now} tv={tv} />
      {view === 'mapa' ? (
        <MapView snapshot={snapshot} now={minuteTick * 15000} tv={tv} onSiteClick={onSiteClick} />
      ) : view === 'wifi' ? (
        <WifiTvView refreshKey={snapshot.generatedAt} />
      ) : total === 0 ? (
        <div className="allgood empty">
          <div>
            <div className="allgood-icon neutral"><Icon name="building" /></div>
            <h2>Nenhuma filial cadastrada ainda</h2>
            {!tv && <p>Cadastre em <b>Filiais</b> e <b>Equipamentos</b> no menu ao lado.</p>}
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

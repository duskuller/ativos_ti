// Painel completo (usado em "/" dentro do admin e em "/tv" em tela cheia).
import { useMemo } from 'react';
import type { CategoryView, DashboardSnapshot, SiteView } from '../../api/types';
import type { RealtimeState } from '../../realtime';
import { useNow } from '../../lib/useNow';
import { AgentBanner } from './AgentBanner';
import { CategoryBoard } from './CategoryBoard';
import { DashboardHeader } from './DashboardHeader';
import { EventsStrip } from './EventsStrip';
import { NetworkMap } from './NetworkMap';

interface Props {
  snapshot: DashboardSnapshot;
  connection: RealtimeState;
  tv: boolean;
  onSiteClick?: (site: SiteView) => void;
}

export function DashboardView({ snapshot, connection, tv, onSiteClick }: Props) {
  const now = useNow(15000);

  // Quadros em 2 colunas independentes (alternando a ordem: 1ª esquerda, 2ª direita, ...).
  // Quadros "tudo ok" ocupam só a altura natural; os com problema dividem o resto
  // proporcionalmente ao conteúdo (e rolam por dentro se não couber).
  const columns = useMemo(() => {
    const cols: CategoryView[][] = [[], []];
    snapshot.categories.forEach((c, i) => cols[i % 2].push(c));
    return cols;
  }, [snapshot.categories]);

  return (
    <div className={`dashboard${tv ? ' tv' : ''}`}>
      <DashboardHeader snapshot={snapshot} connection={connection} tv={tv} />
      <AgentBanner agent={snapshot.agent} now={now} tv={tv} />
      <main className="dash-main">
        <NetworkMap sites={snapshot.sites} now={now} onSiteClick={onSiteClick} />
        <div className="boards">
          {snapshot.categories.length === 0 ? (
            <div className="empty-boards">Nenhum equipamento cadastrado ainda.</div>
          ) : columns.map((col, i) => (
            <div className="boards-col" key={i}>
              {col.map((c) => (
                <CategoryBoard key={c.category} cat={c} now={now} tv={tv} grow={boardWeight(c)} />
              ))}
            </div>
          ))}
        </div>
      </main>
      <EventsStrip events={snapshot.recentEvents} />
    </div>
  );
}

/** Peso do quadro na coluna (≈ linhas de conteúdo). 0 = altura natural (sem problemas). */
function boardWeight(c: CategoryView): number {
  if (c.items.length === 0) return 0;
  return c.items.slice(0, 4).reduce((sum, p) => sum + 3.4 + ((p.reason?.length ?? 0) > 38 ? 1 : 0), 3);
}

// Painel completo (usado em "/" dentro do admin e em "/tv" em tela cheia).
import { useMemo } from 'react';
import type { DashboardSnapshot, SiteView } from '../../api/types';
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

  // Linhas da grade (2 colunas): quadros com problemas ganham mais altura.
  const rowTemplate = useMemo(() => {
    const cats = snapshot.categories;
    const rows: string[] = [];
    for (let i = 0; i < cats.length; i += 2) {
      const n = Math.max(cats[i].items.length, cats[i + 1]?.items.length ?? 0);
      const weight = n === 0 ? 1 : Math.min(1.4 + n * 0.75, 4);
      rows.push(`minmax(0, ${weight.toFixed(2)}fr)`);
    }
    return rows.join(' ');
  }, [snapshot.categories]);

  return (
    <div className={`dashboard${tv ? ' tv' : ''}`}>
      <DashboardHeader snapshot={snapshot} connection={connection} tv={tv} />
      <AgentBanner agent={snapshot.agent} now={now} tv={tv} />
      <main className="dash-main">
        <NetworkMap sites={snapshot.sites} now={now} onSiteClick={onSiteClick} />
        <div className="boards" style={{ gridTemplateRows: rowTemplate }}>
          {snapshot.categories.length === 0 && (
            <div className="empty-boards">Nenhum equipamento cadastrado ainda.</div>
          )}
          {snapshot.categories.map((c) => (
            <CategoryBoard key={c.category} cat={c} now={now} tv={tv} />
          ))}
        </div>
      </main>
      <EventsStrip events={snapshot.recentEvents} />
    </div>
  );
}

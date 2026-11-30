// Painel completo (usado em "/" dentro do admin e em "/tv" em tela cheia).
import { useMemo } from 'react';
import type { CategoryView, DashboardSnapshot, SiteView } from '../../api/types';
import type { RealtimeState } from '../../realtime';
import { useNow } from '../../lib/useNow';
import { AgentBanner } from './AgentBanner';
import { CategoryBoard, OkTiles } from './CategoryBoard';
import { DashboardHeader } from './DashboardHeader';
import { EventsStrip } from './EventsStrip';
import { NetworkMap } from './NetworkMap';
import { Icon } from '../Icon';

interface Props {
  snapshot: DashboardSnapshot;
  connection: RealtimeState;
  tv: boolean;
  onSiteClick?: (site: SiteView) => void;
}

export function DashboardView({ snapshot, connection, tv, onSiteClick }: Props) {
  const now = useNow(15000);

  // Categorias com problema viram quadros grandes; as que estão "tudo ok" viram blocos
  // compactos embaixo — assim sobra altura para mostrar os problemas por inteiro na TV.
  const { problemCols, okCats } = useMemo(() => {
    const withItems = snapshot.categories.filter((c) => c.items.length > 0);
    const ok = snapshot.categories.filter((c) => c.items.length === 0);
    // Distribui os quadros em 2 colunas equilibrando a altura estimada (1 coluna se houver só um quadro).
    const ncols = withItems.length > 1 ? 2 : 1;
    const cols: CategoryView[][] = Array.from({ length: ncols }, () => []);
    const weight = new Array(ncols).fill(0);
    for (const c of withItems) {
      const i = weight.indexOf(Math.min(...weight));
      cols[i].push(c);
      weight[i] += 1.2 + c.items.length;
    }
    return { problemCols: cols, okCats: ok };
  }, [snapshot.categories]);

  const allOk = snapshot.categories.length > 0 && problemCols.every((c) => c.length === 0);

  return (
    <div className={`dashboard${tv ? ' tv' : ''}`}>
      <DashboardHeader snapshot={snapshot} connection={connection} tv={tv} />
      <AgentBanner agent={snapshot.agent} now={now} tv={tv} />
      <main className="dash-main">
        <NetworkMap sites={snapshot.sites} now={now} onSiteClick={onSiteClick} />
        <div className="boards">
          {snapshot.categories.length === 0 ? (
            <div className="empty-boards">
              <Icon name="server" size={40} />
              <strong>Nenhum equipamento cadastrado ainda</strong>
              {!tv && <span>Cadastre em <b>Unidades</b> e <b>Equipamentos</b> no menu ao lado.</span>}
            </div>
          ) : (
            <>
              {allOk ? (
                <div className="all-ok" role="status">
                  <Icon name="checkCircle" size={56} />
                  <strong>Tudo operando</strong>
                  <span>Nenhum problema no momento.</span>
                </div>
              ) : (
                <div className={`boards-cols cols-${problemCols.length}`}>
                  {problemCols.map((col, i) => (
                    <div className="boards-col" key={i}>
                      {col.map((c) => (
                        <CategoryBoard key={c.category} cat={c} now={now} tv={tv} />
                      ))}
                    </div>
                  ))}
                </div>
              )}
              {okCats.length > 0 && <OkTiles cats={okCats} />}
            </>
          )}
        </div>
      </main>
      <EventsStrip events={snapshot.recentEvents} />
    </div>
  );
}

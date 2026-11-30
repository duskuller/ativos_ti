// Histórico: disponibilidade do link por unidade e lista de quedas.
import { useState } from 'react';
import { api } from '../api';
import { StatusBadge } from '../components/StatusBadge';
import { Icon } from '../components/Icon';
import type { OutageItem } from '../api';
import { EmptyState, ErrorBox, Loading, PageHeader, PercentBar } from '../components/ui';
import { fmtDateTime, fmtDuration } from '../lib/format';
import { CATEGORY_LABELS } from '../lib/labels';
import { useAsync } from '../lib/useAsync';

const PERIODS = [7, 30, 90];

function matches(o: OutageItem, q: string) {
  const t = q.trim().toLowerCase();
  return !t || [o.siteName, o.deviceName, o.ip, o.reason ?? ''].some((v) => v.toLowerCase().includes(t));
}

export function HistoryPage() {
  const [days, setDays] = useState(30);
  const [q, setQ] = useState('');
  const { data, error, loading, reload } = useAsync(() => api.outages(days), [days]);

  return (
    <div className="page">
      <PageHeader
        title="Histórico"
        subtitle="Quedas registradas e disponibilidade do link de cada unidade."
        actions={
          <div className="segmented" role="group" aria-label="Período">
            {PERIODS.map((p) => (
              <button key={p} className={p === days ? 'active' : ''} onClick={() => setDays(p)}>{p} dias</button>
            ))}
          </div>
        }
      />
      {error && <ErrorBox error={error} onRetry={reload} />}
      {loading && !data && <Loading />}
      {data && (
        <>
          <section className="panel">
            <h2 className="panel-title">Disponibilidade do link por unidade</h2>
            {data.availability.length === 0 && <div className="muted">Sem dados no período.</div>}
            <div className="avail-list">
              {[...data.availability].sort((a, b) => a.percent - b.percent).map((a) => {
                const tone = a.percent >= 99.5 ? 'ok' : a.percent >= 97 ? 'warn' : 'down';
                return (
                  <div key={a.siteId} className="avail-row">
                    <span className="avail-name">{a.siteName}</span>
                    <PercentBar percent={a.percent} tone={tone} />
                    <span className={`avail-pct tone-text-${tone}`}>{a.percent.toLocaleString('pt-BR', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}%</span>
                  </div>
                );
              })}
            </div>
          </section>

          <section className="panel">
            <h2 className="panel-title">Quedas <span className="muted">· {data.items.length}</span></h2>
            {data.items.length > 0 && (
              <div className="filters">
                <div className="search-input">
                  <Icon name="search" size={16} />
                  <input type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Filtrar por unidade, equipamento, IP ou motivo…" aria-label="Filtrar quedas" />
                </div>
              </div>
            )}
            {data.items.length === 0 ? (
              <EmptyState icon="checkCircle" title="Nenhuma queda no período" />
            ) : (
              <div className="table-wrap">
                <table className="table cards-sm">
                  <thead>
                    <tr><th>Início</th><th>Fim</th><th className="num">Duração</th><th>Unidade</th><th>Equipamento</th><th>Categoria</th><th>Status</th><th>Motivo</th></tr>
                  </thead>
                  <tbody>
                    {data.items.filter((o) => matches(o, q)).map((o) => (
                      <tr key={o.id}>
                        <td data-label="Início">{fmtDateTime(o.startedAt)}</td>
                        <td data-label="Fim">{o.endedAt ? fmtDateTime(o.endedAt) : <span className="down-text strong">em andamento</span>}</td>
                        <td className="num strong" data-label="Duração">{fmtDuration(o.durationSeconds)}</td>
                        <td data-label="Unidade">{o.siteName}</td>
                        <td data-label="Equipamento">{o.deviceName} <span className="mono muted">{o.ip}</span></td>
                        <td data-label="Categoria">{CATEGORY_LABELS[o.category]}</td>
                        <td><StatusBadge status={o.status} /></td>
                        <td className="muted">{o.reason ?? ''}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        </>
      )}
    </div>
  );
}

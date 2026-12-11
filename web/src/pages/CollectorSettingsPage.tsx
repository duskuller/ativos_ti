// Configurações → Coletor de atualizações: números e máquinas sem cadastro. Chave/GPO: Configurações → Computadores.
import { Link } from 'react-router-dom';
import { api, errorMessage } from '../api';
import { Icon } from '../components/Icon';
import { EmptyState, ErrorBox, Loading, PageHeader } from '../components/ui';
import { fmtAgo, fmtDateTime } from '../lib/format';
import { useAsync } from '../lib/useAsync';
import { useNow } from '../lib/useNow';

export function CollectorSettingsPage() {
  const now = useNow(60_000);
  const status = useAsync(() => api.collector.get());
  const unlinked = useAsync(() => api.collector.unlinked());
  async function removeMachine(id: string, host: string) {
    if (!confirm(`Remover "${host}" da lista? Se o coletor continuar instalado nela, ela volta na próxima coleta.`)) return;
    try { await api.collector.removeMachine(id); await unlinked.reload(); await status.reload(); } catch (e) { alert(errorMessage(e)); }
  }

  const s = status.data;
  return (
    <div className="page">
      <PageHeader title="Coletor de atualizações"
        subtitle="Mostra a versão do Windows e as atualizações pendentes (Windows, Office, drivers e programas) de cada computador, nas colunas SO e Atualizações de Equipamentos." />
      {status.error && <ErrorBox error={status.error} onRetry={status.reload} />}
      {status.loading && !s && <Loading />}

      {s && (
        <div className="updates-kpis">
          <div className="panel kpi-box"><div className="kpi-label">Computadores</div><div className="kpi-value">{s.machines}</div><div className="muted small">já enviaram dados</div></div>
          <div className="panel kpi-box"><div className="kpi-label">Últimas 24 h</div><div className="kpi-value">{s.last24h}</div><div className="muted small">enviaram hoje</div></div>
          <div className="panel kpi-box"><div className="kpi-label">Sem cadastro</div><div className={`kpi-value ${s.unlinked > 0 ? 'tone-text-warn' : ''}`}>{s.unlinked}</div><div className="muted small">veja a lista abaixo</div></div>
        </div>
      )}

      <div className="panel updates-card">
        <h3 className="section-title">Instalar nos computadores</h3>
        <p className="help">A chave e a GPO ficam em <Link to="/configuracoes/computadores"><b>Configurações → Computadores (GPO)</b></Link>: uma chave e uma GPO
          instalam o coletor e o acesso remoto juntos. O coletor roda 1x por dia (entre 12h e 14h) e 15 minutos depois de ligar, sem atrapalhar o usuário.</p>
        {s?.configured && <p className="muted small">Chave em uso: <code>{s.keyPrefix}…</code> criada {s.keyCreatedAt ? fmtDateTime(s.keyCreatedAt) : ''}.</p>}
      </div>

      <div className="panel updates-card">
        <h3 className="section-title">3. Computadores sem cadastro</h3>
        <p className="help">Enviaram dados, mas nenhum equipamento tem o mesmo IP ou nome. Cadastre para ver o SO e as atualizações em Equipamentos.</p>
        {unlinked.error && <ErrorBox error={unlinked.error} onRetry={unlinked.reload} />}
        {unlinked.data && unlinked.data.length === 0 && <EmptyState icon="checkCircle" title="Todos os computadores que enviaram dados estão cadastrados" />}
        {unlinked.data && unlinked.data.length > 0 && (
          <div className="table-wrap">
            <table className="table cards-sm">
              <thead><tr><th>Computador</th><th>IP</th><th>SO</th><th className="num">Pendentes</th><th>Última coleta</th><th><span className="sr-only">Ações</span></th></tr></thead>
              <tbody>
                {unlinked.data.map((m) => (
                  <tr key={m.id}>
                    <td className="strong">{m.hostname}{m.domain && <span className="muted small">.{m.domain}</span>}</td>
                    <td data-label="IP" className="mono">{m.ips.join(', ') || '—'}</td>
                    <td data-label="SO">{m.os ?? '—'}</td>
                    <td data-label="Pendentes" className="num">{m.pending}</td>
                    <td data-label="Última coleta">{fmtAgo(m.collectedAt, now)}</td>
                    <td className="row-actions">
                      <Link className="btn btn-secondary btn-sm" to={`/cadastro/equipamentos?novo=1&nome=${encodeURIComponent(m.hostname)}&ip=${encodeURIComponent(m.ips[0] ?? m.hostname)}`}>
                        <Icon name="plus" size={14} /> Cadastrar
                      </Link>
                      <button className="icon-btn danger" title="Remover da lista" aria-label={`Remover ${m.hostname}`} onClick={() => removeMachine(m.id, m.hostname)}><Icon name="trash" size={16} /></button>
                    </td>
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

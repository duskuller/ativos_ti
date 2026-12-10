// Configurações → Coletor de atualizações: chave do coletor, como instalar nos PCs e máquinas sem cadastro.
import { useState } from 'react';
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
  const [newKey, setNewKey] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);

  async function generate() {
    if (status.data?.configured && !confirm('Trocar a chave do coletor? Os computadores com a chave antiga param de enviar até você reinstalar o coletor neles com a chave nova.')) return;
    setBusy(true); setError(null);
    try {
      const r = await api.collector.newKey();
      setNewKey(r.key); setCopied(false);
      await status.reload();
    } catch (e) { setError(errorMessage(e)); } finally { setBusy(false); }
  }

  async function removeMachine(id: string, host: string) {
    if (!confirm(`Remover "${host}" da lista? Se o coletor continuar instalado nela, ela volta na próxima coleta.`)) return;
    try { await api.collector.removeMachine(id); await unlinked.reload(); await status.reload(); } catch (e) { alert(errorMessage(e)); }
  }

  const s = status.data;
  const url = s?.serverUrl ?? 'http://ativosti.suaempresa.local';
  const keyText = newKey ?? 'atc_COLE-A-CHAVE-AQUI';
  const command = `powershell -ExecutionPolicy Bypass -File .\\install-coletor.ps1 -ServerUrl ${url} -Key ${keyText} -ColetarAgora`;

  async function copy(text: string) {
    try { await navigator.clipboard.writeText(text); setCopied(true); } catch { /* sem permissão: o texto está visível para copiar */ }
  }

  return (
    <div className="page">
      <PageHeader title="Coletor de atualizações"
        subtitle="Mostra a versão do Windows e as atualizações pendentes (Windows, Office, drivers e programas) de cada computador, nas colunas SO e Atualizações de Equipamentos." />
      {status.error && <ErrorBox error={status.error} onRetry={status.reload} />}
      {error && <ErrorBox error={error} />}
      {status.loading && !s && <Loading />}

      {s && (
        <div className="updates-kpis">
          <div className="panel kpi-box"><div className="kpi-label">Computadores</div><div className="kpi-value">{s.machines}</div><div className="muted small">já enviaram dados</div></div>
          <div className="panel kpi-box"><div className="kpi-label">Últimas 24 h</div><div className="kpi-value">{s.last24h}</div><div className="muted small">enviaram hoje</div></div>
          <div className="panel kpi-box"><div className="kpi-label">Sem cadastro</div><div className={`kpi-value ${s.unlinked > 0 ? 'tone-text-warn' : ''}`}>{s.unlinked}</div><div className="muted small">veja a lista abaixo</div></div>
        </div>
      )}

      <div className="panel updates-card">
        <h3 className="section-title">1. Chave do coletor</h3>
        <p className="help">A chave vai em todos os computadores. Ela é <b>diferente da chave do agente</b> e só serve para enviar SO e atualizações.</p>
        {s?.configured && !newKey && (
          <p>Chave atual: <code>{s.keyPrefix}…</code> criada {s.keyCreatedAt ? fmtDateTime(s.keyCreatedAt) : ''}. Por segurança ela não é mostrada de novo.</p>
        )}
        {newKey && (
          <div className="alert alert-ok" role="status">
            <Icon name="key" size={16} />
            <div className="collector-key">
              <span>Copie agora — ela aparece só esta vez:</span>
              <code>{newKey}</code>
              <button className="btn btn-secondary btn-sm" onClick={() => copy(newKey)}><Icon name="copy" size={14} /> {copied ? 'Copiada' : 'Copiar'}</button>
            </div>
          </div>
        )}
        <button className="btn btn-primary" onClick={generate} disabled={busy || !s}>
          <Icon name="key" size={15} /> {busy ? 'Gerando…' : s?.configured ? 'Trocar chave' : 'Gerar chave'}
        </button>
      </div>

      <div className="panel updates-card">
        <h3 className="section-title">2. Instalar nos computadores</h3>
        <p className="help">Os arquivos estão na pasta <b>coletor</b> do <b>AtivosTI-Agente.zip</b>. O coletor roda 1x por dia (entre 12h e 14h) e 15 minutos depois de ligar, sem atrapalhar o usuário.</p>
        <p><b>Em um computador</b> (PowerShell como administrador, dentro da pasta coletor):</p>
        <pre className="code-block">{command}</pre>
        <p><b>Em todos de uma vez (GPO do domínio)</b>:</p>
        <ol className="help-list">
          <li>Copie a pasta <b>coletor</b> para um compartilhamento com leitura para <b>Computadores do domínio</b> (ex.: <code>\\servidor\AtivosTI\coletor</code>).</li>
          <li>No <b>Gerenciamento de Política de Grupo</b>, crie uma GPO ligada à OU dos computadores.</li>
          <li>Em <b>Configuração do Computador → Políticas → Configurações do Windows → Scripts → Inicialização</b>, aba <b>Scripts</b>, adicione o script <code>powershell.exe</code> com os parâmetros:
            <pre className="code-block">{`-NoProfile -ExecutionPolicy Bypass -File \\\\servidor\\AtivosTI\\coletor\\install-coletor.ps1 -ServerUrl ${url} -Key ${keyText}`}</pre>
          </li>
          <li>Na próxima vez que cada computador ligar, o coletor é instalado e a máquina aparece aqui em até 15 minutos.</li>
        </ol>
        <p className="muted small">Os computadores precisam abrir <b>{url}</b>. O coletor também liga o <b>Microsoft Update</b> no Windows (para listar atualizações do Office). Para remover: <code>uninstall-coletor.ps1</code>.</p>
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

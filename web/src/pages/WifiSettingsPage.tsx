// Configurações → Antenas (Wi-Fi): chave da API do ExtremeCloud IQ, leitura a cada 5 min e antenas sem cadastro.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type WifiSettings } from '../api';
import { Icon } from '../components/Icon';
import { ErrorBox, Field, Loading, PageHeader, Switch } from '../components/ui';
import { fmtAgo, fmtDateTime } from '../lib/format';
import { useAsync } from '../lib/useAsync';
import { useNow } from '../lib/useNow';
import '../styles/wifi.css';

export function WifiSettingsPage() {
  const now = useNow(30_000);
  const settings = useAsync(() => api.wifi.settings());
  const [enabled, setEnabled] = useState(false);
  const [token, setToken] = useState('');
  const [apiUrl, setApiUrl] = useState('');
  const [busy, setBusy] = useState(false);
  const [msg, setMsg] = useState<{ tone: 'ok' | 'warn' | 'down'; text: string } | null>(null);
  const s: WifiSettings | null = settings.data;

  useEffect(() => { if (s) { setEnabled(s.enabled); setApiUrl(s.apiUrl); } }, [s]);

  async function save(next: { enabled: boolean; token?: string | null }) {
    setBusy(true); setMsg(null);
    try {
      const r = await api.wifi.saveSettings({ enabled: next.enabled, apiUrl, token: next.token });
      settings.setData(r);
      setToken('');
      if (r.enabled && next.token !== undefined) await test();
      else setMsg({ tone: 'ok', text: r.enabled ? 'Leitura ligada: os números aparecem em até 5 minutos.' : 'Configuração salva.' });
    } catch (e) { setMsg({ tone: 'down', text: errorMessage(e) }); setEnabled(s?.enabled ?? false); }
    finally { setBusy(false); }
  }

  async function test() {
    setBusy(true); setMsg(null);
    try {
      const r = await api.wifi.sync();
      if (r.settings) settings.setData(r.settings);
      setMsg(r.ok
        ? { tone: r.matched > 0 ? 'ok' : 'warn', text: `Conectado: ${r.found} antenas no ExtremeCloud IQ, ${r.matched} ligadas a equipamentos cadastrados, ${r.clients} aparelhos agora.` }
        : { tone: 'down', text: r.error ?? 'Não foi possível ler o ExtremeCloud IQ.' });
    } catch (e) { setMsg({ tone: 'down', text: errorMessage(e) }); }
    finally { setBusy(false); }
  }

  if (settings.error) return <div className="page"><PageHeader title="Antenas (Wi-Fi)" /><ErrorBox error={settings.error} onRetry={settings.reload} /></div>;
  if (!s) return <div className="page"><PageHeader title="Antenas (Wi-Fi)" /><Loading /></div>;

  return (
    <div className="page wifi-settings">
      <PageHeader title="Antenas (Wi-Fi)" subtitle="ExtremeCloud IQ: quantos aparelhos estão conectados em cada antena, mapa de calor nas plantas e horário de pico." />
      {msg && <div className={`alert alert-${msg.tone}`} role="status"><Icon name={msg.tone === 'ok' ? 'check' : 'alert'} size={16} /> <span>{msg.text}</span></div>}

      <section className="panel">
        <h2 className="panel-title">1. Chave da API do ExtremeCloud IQ</h2>
        <p className="muted">No ExtremeCloud IQ, entre em <b>Global Settings → API Token Management</b> (ou <b>Administration → API Token</b>) e gere uma chave
          com permissão de <b>leitura de equipamentos e clientes</b>. Cole abaixo: ela fica guardada cifrada e nunca volta para a tela.</p>
        <form onSubmit={(e) => { e.preventDefault(); if (token.trim()) void save({ enabled: true, token: token.trim() }); }}>
          <Field label="Chave da API (API Token)" help={s.hasToken ? 'Já existe uma chave salva. Cole outra só se quiser trocar.' : undefined}>
            <div className="input-row">
              <input type="password" autoComplete="off" value={token} onChange={(e) => setToken(e.target.value)}
                placeholder={s.hasToken ? '•••••••• (salva)' : 'Cole a chave aqui'} aria-label="Chave da API" />
              <button className="btn btn-primary" disabled={busy || !token.trim()}>{busy ? 'Salvando…' : 'Salvar e testar'}</button>
            </div>
          </Field>
          <details className="small">
            <summary className="muted">Avançado</summary>
            <Field label="Endereço da API" help="Normalmente não muda.">
              <input value={apiUrl} onChange={(e) => setApiUrl(e.target.value)} className="mono" aria-label="Endereço da API" />
            </Field>
          </details>
        </form>
      </section>

      <section className="panel">
        <h2 className="panel-title">2. Leitura automática</h2>
        <div className="opt">
          <Switch checked={enabled} disabled={busy || (!s.hasToken && !enabled)} label="Ler o ExtremeCloud IQ a cada 5 minutos"
            onChange={(v) => { setEnabled(v); void save({ enabled: v }); }} />
          <div className="opt-text"><b>Ler o ExtremeCloud IQ a cada 5 minutos</b>
            <div className="muted small">O servidor do Ativos TI precisa acessar a internet (api.extremecloudiq.com, porta 443).</div></div>
        </div>
        <dl className="kv-list">
          <dt>Última leitura</dt>
          <dd>{s.lastSyncAt ? <>{fmtDateTime(s.lastSyncAt)} <span className="muted">({fmtAgo(s.lastSyncAt, now)})</span></> : '—'}</dd>
          <dt>Situação</dt>
          <dd>{s.lastError ? <span className="tone-text-down">{s.lastError}</span> : s.lastOkAt ? <span className="tone-text-ok">Funcionando</span> : 'Ainda não leu'}</dd>
          <dt>Antenas encontradas</dt>
          <dd>{s.apsFound} no ExtremeCloud IQ · {s.apsMatched} ligadas a equipamentos</dd>
        </dl>
        <button className="btn btn-secondary" disabled={busy || !s.hasToken} onClick={() => void test()}><Icon name="refresh" size={15} /> Ler agora</button>
      </section>

      <section className="panel">
        <h2 className="panel-title">3. Antenas sem cadastro {s.unmatched.length > 0 && <span className="muted">· {s.unmatched.length}</span>}</h2>
        <p className="muted">Cada antena do ExtremeCloud IQ é ligada ao equipamento cadastrado com o mesmo <b>número de série</b>, <b>IP</b> ou <b>nome</b>.
          Cadastre as que faltam em <Link to="/cadastro/equipamentos">Equipamentos</Link> (tipo Antena / Access Point). Depois, na tela de cada
          filial, envie a planta e arraste as antenas para o lugar.</p>
        {s.unmatched.length === 0 ? <p className="muted small">{s.lastOkAt ? 'Todas as antenas lidas estão cadastradas.' : 'Aparece depois da primeira leitura.'}</p> : (
          <div className="table-wrap">
            <table className="table cards-sm">
              <thead><tr><th>Nome</th><th>IP</th><th>Nº de série</th><th>Modelo</th><th>Aparelhos</th></tr></thead>
              <tbody>
                {s.unmatched.map((a) => (
                  <tr key={a.id}>
                    <td data-label="Nome"><b>{a.name}</b></td>
                    <td data-label="IP" className="mono">{a.ip ?? '—'}</td>
                    <td data-label="Nº de série" className="mono">{a.serial ?? '—'}</td>
                    <td data-label="Modelo">{a.model ?? '—'}</td>
                    <td data-label="Aparelhos">{a.connected === false ? 'desconectada' : a.clients ?? '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  );
}

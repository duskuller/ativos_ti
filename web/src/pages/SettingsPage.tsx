// Configurações: nome da empresa e link da TV.
import { useEffect, useState } from 'react';
import { api, errorMessage } from '../api';
import { useAuth } from '../auth';
import { Icon } from '../components/Icon';
import { CopyButton, ErrorBox, Field, Loading, PageHeader } from '../components/ui';
import { useAsync } from '../lib/useAsync';

export function SettingsPage() {
  const { data, error, loading, reload, setData } = useAsync(() => api.settings.get());
  const { refresh } = useAuth();
  const [name, setName] = useState('');
  const [msg, setMsg] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => { if (data) setName(data.tenantName); }, [data]);

  async function saveName() {
    setBusy(true);
    setMsg(null);
    try {
      await api.settings.update(name.trim());
      setMsg('Salvo.');
      void refresh();
    } catch (e) {
      setMsg(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  async function newLink() {
    if (!confirm('Gerar um novo link da TV? O link atual deixará de funcionar e a TV precisará abrir o novo.')) return;
    try {
      const r = await api.settings.newTvToken();
      setData((d) => (d ? { ...d, tvUrl: r.tvUrl } : d));
    } catch (e) {
      alert(errorMessage(e));
    }
  }

  return (
    <div className="page narrow">
      <PageHeader title="Configurações" />
      {error && <ErrorBox error={error} onRetry={reload} />}
      {loading && !data && <Loading />}
      {data && (
        <>
          <section className="panel">
            <h2 className="panel-title">Empresa</h2>
            <Field label="Nome exibido no painel">
              <div className="input-row">
                <input value={name} onChange={(e) => setName(e.target.value)} />
                <button className="btn btn-primary" onClick={saveName} disabled={busy || !name.trim() || name.trim() === data.tenantName}>Salvar</button>
              </div>
            </Field>
            {msg && <div className="small muted">{msg}</div>}
          </section>

          <section className="panel">
            <h2 className="panel-title"><Icon name="tv" size={18} /> Link da TV</h2>
            <p className="muted">Abra este link no navegador da TV para exibir o painel em tela cheia, sem login. Quem tiver o link consegue ver o painel (somente leitura).</p>
            <div className="input-row">
              <input className="mono" readOnly value={data.tvUrl} onFocus={(e) => e.target.select()} />
              <CopyButton text={data.tvUrl} />
            </div>
            <div className="btn-row">
              <a className="btn btn-secondary" href={data.tvUrl} target="_blank" rel="noreferrer"><Icon name="externalLink" size={15} /> Abrir</a>
              <button className="btn btn-danger-ghost" onClick={newLink}><Icon name="refresh" size={15} /> Gerar novo link</button>
            </div>
            <p className="muted small">Dica: na TV, use o modo tela cheia do navegador (F11) e desative o descanso de tela.</p>
          </section>
        </>
      )}
    </div>
  );
}

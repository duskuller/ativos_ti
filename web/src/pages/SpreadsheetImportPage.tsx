// Equipamentos → Importar planilha: baixar o modelo, enviar .xlsx/.csv, conferir a prévia e importar.
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, errorMessage, type ImportPreview, type ImportResult, type ImportRowStatus } from '../api';
import { Icon } from '../components/Icon';
import { PageHeader } from '../components/ui';
import { CATEGORY_LABELS } from '../lib/labels';

const STATUS: Record<ImportRowStatus, { label: string; cls: string }> = {
  New: { label: 'Novo', cls: 'tag-ok' },
  NewSite: { label: 'Novo + filial nova', cls: 'tag-info' },
  Duplicate: { label: 'Já existe', cls: 'tag-muted' },
  Error: { label: 'Erro', cls: 'tag-critical' },
};

export function SpreadsheetImportPage() {
  const [file, setFile] = useState<File | null>(null);
  const [createSites, setCreateSites] = useState(true);
  const [preview, setPreview] = useState<ImportPreview | null>(null);
  const [result, setResult] = useState<ImportResult | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [onlyProblems, setOnlyProblems] = useState(false);

  async function load(f: File | null, create: boolean) {
    setFile(f);
    setPreview(null);
    setResult(null);
    setError(null);
    if (!f) return;
    setBusy(true);
    try { setPreview(await api.deviceImport.preview(f, create)); }
    catch (e) { setError(errorMessage(e)); }
    finally { setBusy(false); }
  }

  async function doImport() {
    if (!file) return;
    setBusy(true);
    setError(null);
    try { setResult(await api.deviceImport.run(file, createSites)); setPreview(null); }
    catch (e) { setError(errorMessage(e)); }
    finally { setBusy(false); }
  }

  const rows = preview ? preview.rows.filter((r) => !onlyProblems || r.status === 'Error' || r.status === 'Duplicate') : [];

  return (
    <div className="page">
      <PageHeader title="Importar planilha" subtitle="Cadastre vários equipamentos (servidores, switches, impressoras…) de uma vez a partir de uma planilha do Excel." />

      {result ? (
        <section className="panel narrow-panel center">
          <div className="success-icon"><Icon name="checkCircle" size={48} /></div>
          <h2>Importação concluída</h2>
          <p><b>{result.devicesCreated}</b> equipamento(s) e <b>{result.sitesCreated}</b> filial(s) criados{result.skipped > 0 && <>; <b>{result.skipped}</b> linha(s) ignorada(s)</>}.</p>
          {result.sitesCreated > 0 && <p className="muted">Filiais novas entram sem endereço: abra <Link to="/cadastro/unidades">Filiais</Link> para colocá-las no mapa.</p>}
          <div className="btn-row center">
            <Link className="btn btn-primary" to="/cadastro/equipamentos">Ver equipamentos</Link>
            <button className="btn btn-secondary" onClick={() => { setResult(null); setFile(null); }}>Importar outra planilha</button>
          </div>
        </section>
      ) : (
        <>
          <section className="panel narrow-panel">
            <h3>1. Baixe a planilha modelo</h3>
            <p className="muted">
              Preencha a aba <b>Equipamentos</b>: uma linha por equipamento. Obrigatórios: <b>Filial</b>, <b>Nome</b>, <b>IP ou endereço</b> e <b>Tipo</b>.
              A aba <b>Exemplo</b> mostra como fica e a aba <b>Tipos</b> lista os tipos aceitos. Também aceita <b>.csv</b> com as mesmas colunas.
            </p>
            <div className="btn-row">
              <a className="btn btn-secondary" href={api.deviceImport.templateUrl} download><Icon name="download" size={16} /> Baixar planilha modelo (.xlsx)</a>
            </div>

            <h3 style={{ marginTop: 20 }}>2. Envie a planilha preenchida</h3>
            <div className="btn-row">
              <label className="btn btn-primary">
                <Icon name="upload" size={16} /> {file ? 'Escolher outro arquivo' : 'Escolher arquivo'}
                <input type="file" hidden accept=".xlsx,.csv,.txt"
                  onChange={(e) => { void load(e.target.files?.[0] ?? null, createSites); e.target.value = ''; }} />
              </label>
              {file && <span className="muted">{file.name}</span>}
            </div>
            <label className="check-inline">
              <input type="checkbox" checked={createSites} onChange={(e) => { setCreateSites(e.target.checked); if (file) void load(file, e.target.checked); }} />
              Criar filiais que não existem (pelo nome escrito na coluna Filial)
            </label>
            {busy && <p className="muted">Lendo a planilha…</p>}
            {error && <div className="alert alert-down">{error}</div>}
          </section>

          {preview && (
            <>
              <div className="import-summary">
                <span><b>{preview.toCreate}</b> equipamento(s) a importar</span>
                {preview.newSites > 0 && <span><b>{preview.newSites}</b> filial(s) nova(s)</span>}
                {preview.duplicates > 0 && <span><b>{preview.duplicates}</b> já cadastrado(s) — serão ignorados</span>}
                {preview.errors > 0 && <span className="down-text"><b>{preview.errors}</b> com erro — serão ignorados</span>}
                {(preview.errors > 0 || preview.duplicates > 0) && (
                  <label className="check-inline"><input type="checkbox" checked={onlyProblems} onChange={(e) => setOnlyProblems(e.target.checked)} /> Mostrar só os problemas</label>
                )}
              </div>
              <div className="table-wrap">
                <table className="table compact">
                  <thead><tr><th>Linha</th><th>Situação</th><th>Filial</th><th>Nome</th><th>IP / endereço</th><th>Tipo</th><th>Setor</th><th>Aviso</th><th>SNMP</th><th>Observação</th></tr></thead>
                  <tbody>
                    {rows.map((r) => (
                      <tr key={r.line} className={r.status === 'Error' || r.status === 'Duplicate' ? 'row-disabled' : ''}>
                        <td className="muted">{r.line}</td>
                        <td><span className={`tag ${STATUS[r.status].cls}`}>{STATUS[r.status].label}</span></td>
                        <td>{r.site}</td>
                        <td style={{ whiteSpace: 'nowrap' }}>{r.name}</td>
                        <td className="mono" style={{ whiteSpace: 'nowrap' }}>{r.ip}</td>
                        <td>{r.category ? CATEGORY_LABELS[r.category] : '—'}</td>
                        <td>{r.sector ?? '—'}</td>
                        <td>{r.critical ? 'Sim' : '—'}</td>
                        <td>{r.snmp ? (r.monitorResources ? 'Sim + CPU/mem/disco' : 'Sim') : '—'}</td>
                        <td className={r.status === 'Error' ? 'down-text' : 'muted'}>{r.message ?? ''}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <div className="sticky-actions">
                <button className="btn btn-secondary" onClick={() => void load(null, createSites)}><Icon name="arrowLeft" size={16} /> Cancelar</button>
                <button className="btn btn-primary" onClick={doImport} disabled={busy || preview.toCreate === 0}>
                  {busy ? 'Importando…' : `Importar ${preview.toCreate} equipamento(s)`}
                </button>
              </div>
            </>
          )}
        </>
      )}
    </div>
  );
}

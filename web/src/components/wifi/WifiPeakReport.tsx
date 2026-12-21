// Relatórios → Wi-Fi: horário de pico (média de aparelhos por dia da semana × hora) e tabela por antena.
import { useEffect, useState } from 'react';
import type { WifiApReportRow, WifiReport } from '../../api/types';
import type { Sheet } from '../../lib/exportFile';
import { WEEKDAYS, WEEKDAYS_SHORT } from '../../lib/wifi';
import { EmptyState } from '../ui';
import '../../styles/wifi.css';

const ORDER = [1, 2, 3, 4, 5, 6, 0]; // segunda a domingo
const fmt1 = (v: number | null | undefined) => (v == null ? '—' : v.toLocaleString('pt-BR', { maximumFractionDigits: 1 }));
const peakText = (w: number | null, h: number | null) => (w == null || h == null ? '—' : `${WEEKDAYS_SHORT[w]} ${h}h`);

export function WifiPeak({ report, filter, onSheet }: { report: WifiReport; filter: (r: WifiApReportRow) => boolean; onSheet: (s: Sheet) => void }) {
  const p = report.peak;
  const rows = report.aps.filter(filter);
  const [cell, setCell] = useState<{ d: number; h: number } | null>(null);
  const max = Math.max(1, ...p.average.flat().map((v) => v ?? 0));
  // Horas com algum dado (corta a madrugada vazia).
  const hours = Array.from({ length: 24 }, (_, h) => h).filter((h) => ORDER.some((d) => (p.average[d][h] ?? 0) > 0));
  const shownHours = hours.length ? Array.from({ length: hours[hours.length - 1] - hours[0] + 1 }, (_, i) => hours[0] + i) : [];

  useEffect(() => {
    onSheet({
      name: 'Wi-Fi',
      headers: ['Antena', 'Filial', 'Planta', 'Média de aparelhos', 'Máximo visto', 'Horário de pico', 'Média no pico'],
      rows: rows.map((r) => [r.name, r.siteName, r.planName, r.average, r.max, peakText(r.peakWeekday, r.peakHour), r.peakAverage]),
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [report, rows.length, rows.map((r) => r.deviceId).join()]);

  if (p.samples === 0) return <EmptyState icon="wifi" title="Sem leituras de Wi-Fi neste período">
    Ligue a leitura do ExtremeCloud IQ em Configurações → Antenas. O histórico começa a partir da primeira leitura.</EmptyState>;

  const sel = cell ?? (p.peakWeekday != null && p.peakHour != null ? { d: p.peakWeekday, h: p.peakHour } : null);
  return (
    <>
      <div className="reports-kpis">
        <div className="panel kpi-box"><div className="kpi-label">Horário de pico</div>
          <div className="kpi-value">{p.peakWeekday != null && p.peakHour != null ? `${WEEKDAYS_SHORT[p.peakWeekday]} ${p.peakHour}h` : '—'}</div>
          <div className="muted small">média de {fmt1(p.peakAverage)} aparelhos</div></div>
        <div className="panel kpi-box"><div className="kpi-label">Maior número visto</div><div className="kpi-value">{Math.max(0, ...p.max.flat())}</div><div className="muted small">aparelhos ao mesmo tempo</div></div>
        <div className="panel kpi-box"><div className="kpi-label">Antenas com leitura</div><div className="kpi-value">{report.aps.length}</div><div className="muted small">{report.days} dias</div></div>
      </div>

      <section className="panel wifi-peak">
        <h2 className="panel-title">Média de aparelhos por dia e hora</h2>
        <p className="muted small">Soma de todas as antenas{rows.length !== report.aps.length ? ' (filtro de filial aplicado)' : ''}. Clique num quadrado para ver o valor.</p>
        <div className="wifi-peak-scroll">
          <table className="wifi-peak-grid" aria-label="Média de aparelhos conectados por dia da semana e hora">
            <thead><tr><th />{shownHours.map((h) => <th key={h} scope="col">{h}h</th>)}</tr></thead>
            <tbody>
              {ORDER.map((d) => (
                <tr key={d}>
                  <th scope="row">{WEEKDAYS_SHORT[d]}</th>
                  {shownHours.map((h) => {
                    const v = p.average[d][h];
                    const isPeak = d === p.peakWeekday && h === p.peakHour;
                    const on = sel?.d === d && sel.h === h;
                    return (
                      <td key={h}>
                        <button type="button" className={`${isPeak ? 'peak ' : ''}${on ? 'on' : ''}`}
                          style={{ ['--a' as string]: v == null ? 0 : 0.08 + 0.92 * (v / max) }}
                          aria-label={`${WEEKDAYS[d]} ${h}h: ${v == null ? 'sem dados' : `${fmt1(v)} aparelhos em média`}`}
                          onClick={() => setCell({ d, h })} />
                      </td>
                    );
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <div className="wifi-peak-foot">
          <div className="wifi-peak-scale small muted" aria-hidden="true"><span>menos</span><i /><span>mais aparelhos</span></div>
          {sel && <div className="small" role="status"><b>{WEEKDAYS[sel.d]}, {sel.h}h:</b> {fmt1(p.average[sel.d][sel.h])} aparelhos em média · máximo {p.max[sel.d][sel.h]}
            {sel.d === p.peakWeekday && sel.h === p.peakHour && <span className="tag tag-info" style={{ marginLeft: 6 }}>PICO</span>}</div>}
        </div>
      </section>

      {rows.length === 0 ? <EmptyState icon="info" title="Nada para mostrar">Nenhuma antena com esse filtro.</EmptyState> : (
        <div className="table-wrap">
          <table className="table cards-sm reports-table">
            <thead><tr><th>Antena</th><th className="num">Média</th><th className="num">Máximo</th><th>Horário de pico</th><th className="num">Média no pico</th></tr></thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.deviceId}>
                  <td><span className="strong">{r.name}</span><div className="muted small">{[r.siteName, r.planName].filter(Boolean).join(' · ')}</div></td>
                  <td data-label="Média" className="num">{fmt1(r.average)}</td>
                  <td data-label="Máximo" className="num">{r.max ?? '—'}</td>
                  <td data-label="Horário de pico">{r.peakWeekday != null && r.peakHour != null ? `${WEEKDAYS[r.peakWeekday]}, ${r.peakHour}h` : '—'}</td>
                  <td data-label="Média no pico" className="num">{fmt1(r.peakAverage)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="muted small reports-note">Leituras do ExtremeCloud IQ a cada 5 minutos, no fuso configurado em SLA. Antena desconectada não entra na média.</p>
    </>
  );
}

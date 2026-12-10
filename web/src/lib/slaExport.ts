// Planilhas do relatório de SLA (Excel com várias abas; CSV de uma aba).
import type { SlaIncidentRow, SlaReport } from '../api';
import type { Cell, Sheet } from './exportFile';
import { fmtDateTime } from './format';
import { LINK_ROLE_LABELS } from './labels';
import { CAUSE_LABELS, LEVEL_LABELS, OUTCOME_LABELS, fmtMonth, onTimePercent } from './sla';

const round = (v: number | null | undefined, d = 2): number | null => (v == null ? null : Math.round(v * 10 ** d) / 10 ** d);
const minutesBetween = (i: SlaIncidentRow, now: number) =>
  Math.round(((i.endedAt ? new Date(i.endedAt).getTime() : now) - new Date(i.startedAt).getTime()) / 60000);

export type SlaSheetKey = 'resumo' | 'incidentes' | 'abertos' | 'filiais' | 'operadoras' | 'quedas';

export function slaSheets(r: SlaReport, label: string, now = Date.now()): Record<SlaSheetKey, Sheet> {
  const t = r.totals;
  const kv: Cell[][] = [
    ['Empresa', r.tenantName], ['Período', label], ['De', r.from], ['Até', r.to],
    ['Medido desde', r.measuredSince ? fmtDateTime(r.measuredSince) : null],
    ['% no prazo (geral)', round(t.onTimePercent)], ['Meta de % no prazo', r.targets.onTimeTargetPercent ?? 90],
    ['% no prazo — TI', round(t.tiPercent)], ['% no prazo — Operadora', round(t.operadoraPercent)],
    ['Resolvidos no prazo', t.onTime], ['Fora do prazo', t.late], ['Abertos agora', t.openCount], ['Abertos já fora do prazo', t.openLate],
    ['Tempo médio de resolução (min)', round(t.avgResolutionMinutes, 0)],
    ['Disponibilidade das filiais (%)', round(t.availabilityPercent, 3)], ['Meta de disponibilidade (%)', r.targets.availabilityTargetPercent],
    ['Horas sem monitoramento', round(r.unmonitoredHours)],
    [], ['Nível', 'Prazo atual (min)', 'No prazo', 'Fora do prazo', '% no prazo'],
    ...r.byLevel.map((l): Cell[] => [LEVEL_LABELS[l.level], l.targetMinutes, l.onTime, l.late, round(onTimePercent(l.onTime, l.late))]),
    [], ['Mês', '% no prazo'],
    ...r.months.map((m): Cell[] => [fmtMonth(m.month, true), round(m.onTimePercent)]),
  ];
  const incident = (i: SlaIncidentRow): Cell[] => [
    LEVEL_LABELS[i.level], i.siteName, i.deviceName, CAUSE_LABELS[i.cause], fmtDateTime(i.startedAt),
    i.endedAt ? fmtDateTime(i.endedAt) : 'em aberto', minutesBetween(i, now), Math.round(i.countedMinutes),
    i.dueAt ? fmtDateTime(i.dueAt) : null, OUTCOME_LABELS[i.outcome], i.lateMinutes != null ? Math.round(i.lateMinutes) : null,
    i.provider ?? null, i.circuitId ?? null, i.linkRole ? LINK_ROLE_LABELS[i.linkRole] : null,
  ];
  const incidentHeaders = ['Nível', 'Filial', 'Equipamento', 'Causa', 'Início', 'Fim', 'Duração (min)', 'Tempo no prazo (min)',
    'Vencimento', 'Resultado', 'Atraso (min)', 'Operadora', 'Circuito', 'Papel do link'];
  return {
    resumo: { name: 'Resumo', headers: ['Indicador', 'Valor'], rows: kv, filter: false },
    incidentes: { name: 'Incidentes', headers: incidentHeaders, rows: r.incidents.map(incident) },
    abertos: { name: 'Abertos agora', headers: incidentHeaders, rows: r.open.map(incident) },
    filiais: {
      name: 'Filiais',
      headers: ['Filial', 'Operadora', 'Disponibilidade (%)', 'Meta (%)', 'Link fora (min)', 'Queda permitida (min)'],
      rows: r.sites.map((s) => [s.siteName, s.provider, round(s.availabilityPercent, 3), s.targetPercent, Math.round(s.downMinutes), Math.round(s.allowedMinutes)]),
    },
    operadoras: {
      name: 'Operadoras',
      headers: ['Operadora', 'Filiais', 'Links', 'Disponibilidade (%)', 'Quedas', 'Tempo médio de reparo (min)', 'Reparos fora do prazo',
        'Telefone do suporte', 'E-mail do suporte', 'Contrato', 'Prazo de reparo do contrato (h)'],
      rows: r.providers.map((p) => [p.provider, p.sites, p.links ?? null, round(p.availabilityPercent, 3), p.outages,
        round(p.avgRepairMinutes, 0), p.late, p.supportPhone ?? null, p.supportEmail ?? null, p.contractNumber ?? null, p.contractRepairHours ?? null]),
    },
    quedas: {
      name: 'Quedas de link',
      headers: ['Filial', 'Operadora', 'Circuito', 'Papel', 'Caiu', 'Voltou', 'Duração (min)', 'Resultado'],
      rows: r.incidents.filter((i) => i.cause === 'Operadora').map((i) => [i.siteName, i.provider ?? null, i.circuitId ?? null,
        i.linkRole ? LINK_ROLE_LABELS[i.linkRole] : null, fmtDateTime(i.startedAt), i.endedAt ? fmtDateTime(i.endedAt) : 'em aberto',
        minutesBetween(i, now), OUTCOME_LABELS[i.outcome]]),
    },
  };
}

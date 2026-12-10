// Textos do coletor de SO/atualizações (lista de Equipamentos e página de atualizações).
import type { InventorySummary, UpdateKind } from '../api';
import { fmtAgo } from './format';

export const UPDATE_KIND_LABELS: Record<UpdateKind, string> = {
  Security: 'Segurança',
  Critical: 'Críticas',
  Office: 'Office e outros produtos Microsoft',
  Driver: 'Drivers',
  Feature: 'Nova versão do Windows / recursos',
  Other: 'Outras',
  Definition: 'Definições do antivírus (o Windows instala sozinho)',
};
export const UPDATE_KIND_ORDER: UpdateKind[] = ['Security', 'Critical', 'Office', 'Driver', 'Feature', 'Other', 'Definition'];

export type InventoryTone = 'ok' | 'warn' | 'down' | 'unknown';

/** Texto e cor da coluna "Atualizações". Nunca diz "Em dia" com dado velho ou coleta com erro. */
export function updatesCell(s: InventorySummary | null | undefined, now: number): { text: string; tone: InventoryTone; hint: string } {
  if (!s) return { text: '—', tone: 'unknown', hint: 'Coletor não instalado nesta máquina (Configurações → Coletor de atualizações).' };
  const when = `Última coleta ${fmtAgo(s.collectedAt, now)}.`;
  const parts = [`${s.pending - s.apps} do Windows/Office/drivers`, s.appsAvailable ? `${s.apps} programa(s)` : 'programas não verificados (sem winget)'];
  const hint = `${parts.join(' · ')}. ${when}${s.rebootPending ? ' Reinício pendente.' : ''}${s.hasErrors ? ' Parte da coleta falhou (veja os detalhes).' : ''}`;
  if (s.stale) return { text: s.pending > 0 ? `${s.pending} pendentes (antigo)` : `Sem dados recentes`, tone: 'unknown', hint: `Dados com mais de 3 dias. ${hint}` };
  if (s.pending > 0) return { text: `${s.pending} ${s.pending === 1 ? 'pendente' : 'pendentes'}`, tone: s.security > 0 ? 'down' : 'warn', hint };
  if (s.hasErrors) return { text: 'Verificar', tone: 'warn', hint };
  return { text: s.rebootPending ? 'Em dia · reiniciar' : 'Em dia', tone: s.rebootPending ? 'warn' : 'ok', hint };
}

// Velocidade dos links: textos e cores.
const nf = (d: number) => new Intl.NumberFormat('pt-BR', { maximumFractionDigits: d });

/** "188 Mb/s", "3,3 Mb/s", "1,25 Gb/s" (igual ao TrafficRules.FormatMbps do servidor). */
export function formatMbps(mbps: number): string {
  if (mbps >= 1000) return `${nf(2).format(mbps / 1000)} Gb/s`;
  if (mbps >= 10) return `${nf(0).format(Math.round(mbps))} Mb/s`;
  return `${nf(1).format(Math.round(mbps * 10) / 10)} Mb/s`;
}

/** Faixa de cor da barra: verde até 75%, laranja até 90%, vermelho acima. */
export function trafficTone(percent: number | null | undefined): 'ok' | 'warn' | 'bad' {
  if (percent == null) return 'ok';
  return percent >= 90 ? 'bad' : percent >= 75 ? 'warn' : 'ok';
}

// Antenas (ExtremeCloud IQ): cores das faixas, desenho do mapa de calor e conversão de PDF em imagem.
import type { WifiAp, WifiLevel } from '../api/types';

export type WifiTone = 'ok' | 'warn' | 'down' | 'off';

export const WIFI_LEVEL_LABEL: Record<WifiLevel, string> = { Normal: 'tranquila', Busy: 'movimentada', Full: 'cheia' };

/** Faixa com um número de aparelhos (ex.: hora escolhida na régua), pelos limites da antena. */
export function levelOf(clients: number, ap: Pick<WifiAp, 'warnAbove' | 'fullAbove'>): WifiLevel {
  return clients > ap.fullAbove ? 'Full' : clients > ap.warnAbove ? 'Busy' : 'Normal';
}

export function toneOf(clients: number | null | undefined, ap: Pick<WifiAp, 'warnAbove' | 'fullAbove' | 'connected'>): WifiTone {
  if (clients == null || ap.connected === false) return 'off';
  const l = levelOf(clients, ap);
  return l === 'Full' ? 'down' : l === 'Busy' ? 'warn' : 'ok';
}

export const fmtClients = (n: number) => `${n} ${n === 1 ? 'aparelho' : 'aparelhos'}`;
export const WEEKDAYS = ['domingo', 'segunda', 'terça', 'quarta', 'quinta', 'sexta', 'sábado'];
export const WEEKDAYS_SHORT = ['Dom', 'Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb'];

// Densidade (≈ aparelhos perto do ponto) → cor RGBA. Escala do leiaute aprovado: verde, amarelo, laranja, vermelho.
const STOPS: [number, [number, number, number, number]][] = [
  [0, [52, 199, 89, 0]], [4, [52, 199, 89, 0.12]], [14, [52, 199, 89, 0.38]],
  [24, [255, 204, 0, 0.48]], [34, [255, 149, 0, 0.55]], [46, [255, 59, 48, 0.62]],
];

function colorAt(v: number): [number, number, number, number] {
  const last = STOPS[STOPS.length - 1];
  if (v >= last[0]) return last[1];
  for (let i = 1; i < STOPS.length; i++) {
    if (v < STOPS[i][0]) {
      const [a, c1] = STOPS[i - 1];
      const [b, c2] = STOPS[i];
      const t = (v - a) / (b - a);
      return c1.map((x, k) => x + (c2[k] - x) * t) as [number, number, number, number];
    }
  }
  return last[1];
}

export interface HeatPoint { x: number; y: number; clients: number; fullAbove: number }

/**
 * Desenha o mapa de calor num canvas pequeno (o CSS amplia com suavização). x/y de 0 a 1; o "alcance" de cada antena é
 * ~12% da largura da planta. A densidade é normalizada pelo limite da antena (40 = vermelho no padrão).
 */
export function drawHeat(canvas: HTMLCanvasElement, points: HeatPoint[], aspect: number, boost = 1) {
  const W = 220;
  const H = Math.max(40, Math.round(W / Math.max(0.2, aspect)));
  if (canvas.width !== W) canvas.width = W;
  if (canvas.height !== H) canvas.height = H;
  const g = canvas.getContext('2d');
  if (!g) return;
  const img = g.createImageData(W, H);
  const sig = 0.125 * W;
  const two = 2 * sig * sig;
  const pts = points.filter((p) => p.clients > 0).map((p) => ({ px: p.x * W, py: p.y * H, n: (p.clients * 40) / Math.max(1, p.fullAbove) }));
  for (let y = 0; y < H; y++) {
    for (let x = 0; x < W; x++) {
      let v = 0;
      for (const p of pts) {
        const d2 = (x - p.px) ** 2 + (y - p.py) ** 2;
        if (d2 < 9 * sig * sig) v += p.n * Math.exp(-d2 / two);
      }
      const [r, gg, b, a] = colorAt(v);
      const o = (y * W + x) * 4;
      img.data[o] = r; img.data[o + 1] = gg; img.data[o + 2] = b; img.data[o + 3] = Math.min(255, a * 255 * boost);
    }
  }
  g.putImageData(img, 0, 0);
}

/** Limite de tamanho da imagem enviada (o servidor aceita até 10 MB e 10.000 px). */
const MAX_SIDE = 4000;

/** Converte a planta escolhida em imagem: PDF (cada página vira um andar), PNG/JPG/WebP (reduz se for gigante). */
export async function planImagesFromFile(file: File): Promise<{ blob: Blob; name: string }[]> {
  const base = file.name.replace(/\.[^.]+$/, '').slice(0, 50) || 'Planta';
  if (file.type === 'application/pdf' || /\.pdf$/i.test(file.name)) {
    const pdfjs = await import('pdfjs-dist');
    const worker = (await import('pdfjs-dist/build/pdf.worker.min.mjs?url')).default;
    pdfjs.GlobalWorkerOptions.workerSrc = worker;
    const doc = await pdfjs.getDocument({ data: new Uint8Array(await file.arrayBuffer()), isEvalSupported: false }).promise;
    const out: { blob: Blob; name: string }[] = [];
    const pages = Math.min(doc.numPages, 10);
    for (let i = 1; i <= pages; i++) {
      const page = await doc.getPage(i);
      const v1 = page.getViewport({ scale: 1 });
      const scale = Math.min(3, 2400 / Math.max(v1.width, v1.height));
      const vp = page.getViewport({ scale });
      const c = document.createElement('canvas');
      c.width = Math.round(vp.width); c.height = Math.round(vp.height);
      const ctx = c.getContext('2d')!;
      ctx.fillStyle = '#ffffff';
      ctx.fillRect(0, 0, c.width, c.height);
      await page.render({ canvasContext: ctx, viewport: vp }).promise;
      out.push({ blob: await toPng(c), name: pages > 1 ? `${base} · página ${i}` : base });
    }
    await doc.destroy();
    return out;
  }
  if (!/^image\/(png|jpeg|webp)$/.test(file.type)) throw new Error('Use uma imagem (PNG, JPG ou WebP) ou um PDF.');
  const bmp = await createImageBitmap(file);
  const big = Math.max(bmp.width, bmp.height);
  if (big <= MAX_SIDE && file.size <= 8 * 1024 * 1024) { bmp.close(); return [{ blob: file, name: base }]; }
  const k = Math.min(1, MAX_SIDE / big);
  const c = document.createElement('canvas');
  c.width = Math.round(bmp.width * k); c.height = Math.round(bmp.height * k);
  c.getContext('2d')!.drawImage(bmp, 0, 0, c.width, c.height);
  bmp.close();
  return [{ blob: await toPng(c), name: base }];
}

function toPng(c: HTMLCanvasElement): Promise<Blob> {
  return new Promise((resolve, reject) => c.toBlob((b) => (b ? resolve(b) : reject(new Error('Não foi possível gerar a imagem.'))), 'image/png'));
}

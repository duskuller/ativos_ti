// Rótulos permanentes com o nome das unidades, posicionados para não se sobreporem
// (tenta direita, esquerda, acima, abaixo; se nada couber, omite). Recalcula a cada zoom/movimento.
import { useMemo, useState } from 'react';
import { Marker, useMap, useMapEvents } from 'react-leaflet';
import L from 'leaflet';
import type { SiteView } from '../../api/types';
import { siteTone } from '../../lib/labels';

type Located = SiteView & { lat: number; lon: number };
type Box = [number, number, number, number]; // x1, y1, x2, y2
type Dir = 'right' | 'left' | 'top' | 'bottom';

export const markerRadius = (s: SiteView) => (s.isHq ? 13 : 9);

let canvas: HTMLCanvasElement | null = null;
function textWidth(text: string, fontPx: number, bold: boolean) {
  canvas ??= document.createElement('canvas');
  const ctx = canvas.getContext('2d')!;
  ctx.font = `${bold ? 800 : 600} ${fontPx}px Inter, system-ui, sans-serif`;
  return ctx.measureText(text).width;
}

const overlaps = (a: Box, b: Box) => a[0] < b[2] && a[2] > b[0] && a[1] < b[3] && a[3] > b[1];

export function SiteLabels({ sites }: { sites: Located[] }) {
  const map = useMap();
  const [tick, setTick] = useState(0);
  const bump = () => setTick((t) => t + 1);
  useMapEvents({ zoomend: bump, moveend: bump, resize: bump });

  const fontPx = useMemo(() => {
    const fs = parseFloat(getComputedStyle(map.getContainer()).fontSize) || 14;
    return Math.max(12.5, Math.round(fs * 0.85 * 10) / 10);
  }, [map]);

  const placed = useMemo(() => {
    const h = fontPx + 8;
    const size = map.getSize();
    const pts = sites.map((s) => ({ s, p: map.latLngToContainerPoint([s.lat, s.lon]), r: markerRadius(s) }));
    const inside = (b: Box) => b[0] >= 2 && b[1] >= 2 && b[2] <= size.x - 2 && b[3] <= size.y - 2;
    const obstacles: Box[] = pts.map(({ p, r }) => [p.x - r - 2, p.y - r - 2, p.x + r + 2, p.y + r + 2]);
    const order = [...pts].sort((a, b) => Number(b.s.isHq) - Number(a.s.isHq) || a.p.y - b.p.y);

    return order.map(({ s, p, r }) => {
      const w = textWidth(s.name, fontPx, s.isHq) + 18;
      const gap = r + 5;
      const cands: { dir: Dir; box: Box; anchor: [number, number] }[] = [
        { dir: 'right', box: [p.x + gap, p.y - h / 2, p.x + gap + w, p.y + h / 2], anchor: [-gap, h / 2] },
        { dir: 'left', box: [p.x - gap - w, p.y - h / 2, p.x - gap, p.y + h / 2], anchor: [w + gap, h / 2] },
        { dir: 'top', box: [p.x - w / 2, p.y - gap - h, p.x + w / 2, p.y - gap], anchor: [w / 2, gap + h] },
        { dir: 'bottom', box: [p.x - w / 2, p.y + gap, p.x + w / 2, p.y + gap + h], anchor: [w / 2, -gap] },
      ];
      // Sem espaço livre: omite o rótulo (o nome continua no tooltip), exceto o da matriz.
      const best = cands.find((c) => inside(c.box) && !obstacles.some((o) => overlaps(o, c.box)))
        ?? (s.isHq ? cands.find((c) => inside(c.box)) ?? cands[0] : null);
      if (!best) return null;
      obstacles.push(best.box);
      return { s, w, h, ...best };
    }).filter((x): x is NonNullable<typeof x> => x !== null);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sites, map, tick, fontPx]);

  return (
    <>
      {placed.map(({ s, w, h, dir, anchor }) => (
        <Marker
          key={`label-${s.id}`}
          position={[s.lat, s.lon]}
          interactive={false}
          keyboard={false}
          icon={L.divIcon({
            className: `site-label${s.isHq ? ' hq' : ''} tone-${siteTone(s.status)} dir-${dir}`,
            html: `<span style="font-size:${fontPx}px;height:${h}px">${escapeHtml(s.name)}</span>`,
            iconSize: [w, h],
            iconAnchor: anchor,
          })}
        />
      ))}
    </>
  );
}

function escapeHtml(s: string) {
  return s.replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]!));
}

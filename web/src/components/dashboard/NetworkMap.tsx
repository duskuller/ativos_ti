// Mapa das unidades com linhas Matriz → Filial coloridas pelo status do link.
import { useEffect, useMemo, useState } from 'react';
import { CircleMarker, GeoJSON, MapContainer, Pane, Polyline, TileLayer, Tooltip, useMap } from 'react-leaflet';
import type { FeatureCollection } from 'geojson';
import L from 'leaflet';
import type { DeviceStatus, SiteView } from '../../api/types';
import { fmtAgo, fmtTime } from '../../lib/format';
import { SITE_STATUS_LABELS, TONE_COLORS, deviceTone, siteTone } from '../../lib/labels';
import { SiteLabels, markerRadius } from './SiteLabels';
import { DARK_TILES, DEFAULT_CENTER, DEFAULT_ZOOM, TILE_ATTRIBUTION } from '../map/tiles';

interface Props {
  sites: SiteView[];
  now: number;
  onSiteClick?: (site: SiteView) => void;
}

type Located = SiteView & { lat: number; lon: number };

export function NetworkMap({ sites, now, onSiteClick }: Props) {
  const located = useMemo(() => sites.filter((s): s is Located => s.lat != null && s.lon != null), [sites]);
  const hq = located.find((s) => s.isHq);
  const missing = sites.length - located.length;

  return (
    <div className="map-wrap">
      <MapContainer
        center={DEFAULT_CENTER} zoom={DEFAULT_ZOOM} zoomControl={false} attributionControl
        className="netmap-map" preferCanvas={false} zoomSnap={0.25}
      >
        <TileLayer url={DARK_TILES} attribution={TILE_ATTRIBUTION} subdomains="abcd" maxZoom={19} />
        <StateOutlines />
        <FitToSites sites={located} />

        {hq && located.filter((s) => !s.isHq).map((s) => (
          <Polyline
            key={`line-${s.id}`}
            positions={[[hq.lat, hq.lon], [s.lat, s.lon]]}
            pathOptions={lineStyle(s.linkStatus)}
            interactive={false}
          />
        ))}

        {located.map((s) => (
          <SiteMarker key={s.id} site={s} now={now} onClick={onSiteClick} />
        ))}
        <SiteLabels sites={located} />
      </MapContainer>

      <MapLegend />
      {missing > 0 && (
        <div className="map-note">{missing} unidade(s) sem localização no mapa</div>
      )}
    </div>
  );
}

function lineStyle(status: DeviceStatus | null): L.PathOptions {
  switch (status) {
    case 'Up': return { color: TONE_COLORS.ok, weight: 2.5, opacity: 0.75 };
    case 'Degraded': return { color: TONE_COLORS.warn, weight: 3, opacity: 0.9 };
    case 'Down': return { color: TONE_COLORS.down, weight: 3.5, opacity: 0.95, dashArray: '8 8', className: 'line-down' };
    default: return { color: TONE_COLORS.unknown, weight: 2, opacity: 0.6, dashArray: '2 6' };
  }
}

function SiteMarker({ site, now, onClick }: { site: Located; now: number; onClick?: (s: SiteView) => void }) {
  const tone = siteTone(site.status);
  const color = TONE_COLORS[tone];
  const radius = markerRadius(site);
  const handlers = onClick ? { click: () => onClick(site) } : undefined;

  return (
    <>
      {site.status === 'LinkDown' && (
        <CircleMarker
          center={[site.lat, site.lon]} radius={radius} interactive={false}
          pathOptions={{ color, fillColor: color, fillOpacity: 0.35, weight: 2, className: 'pulse-ring' }}
        />
      )}
      {site.isHq && (
        <CircleMarker
          center={[site.lat, site.lon]} radius={radius + 6} interactive={false}
          pathOptions={{ color: '#e6edf7', weight: 1.5, opacity: 0.6, fill: false, dashArray: '3 4' }}
        />
      )}
      <CircleMarker
        center={[site.lat, site.lon]} radius={radius} eventHandlers={handlers}
        pathOptions={{
          color: site.isHq ? '#e6edf7' : '#0b1220', weight: site.isHq ? 3 : 2,
          fillColor: color, fillOpacity: 1, className: onClick ? 'site-dot clickable' : 'site-dot',
        }}
      >
        <Tooltip direction="top" offset={[0, -radius]} className="site-tip" opacity={1}>
          <SiteTip site={site} now={now} />
        </Tooltip>
      </CircleMarker>
    </>
  );
}

function SiteTip({ site, now }: { site: Located; now: number }) {
  const tone = siteTone(site.status);
  return (
    <div className="tip">
      <div className="tip-title">{site.name}{site.isHq && <span className="tip-hq">MATRIZ</span>}</div>
      {(site.city || site.state) && <div className="tip-sub">{[site.city, site.state].filter(Boolean).join(' / ')}</div>}
      <div className={`tip-status tone-${tone}`}>{SITE_STATUS_LABELS[site.status]}</div>
      {site.linkDownSince && (
        <div className="tip-down">Link fora desde {fmtTime(site.linkDownSince)} ({fmtAgo(site.linkDownSince, now)})</div>
      )}
      <div className="tip-row">
        <span>Link</span>
        <b className={`tone-text-${deviceTone(site.linkStatus)}`}>
          {site.linkLatencyMs != null ? `${Math.round(site.linkLatencyMs)} ms` : '—'}
          {site.linkLossPercent != null ? ` · perda ${Math.round(site.linkLossPercent)}%` : ''}
        </b>
      </div>
      <div className="tip-row"><span>Equipamentos</span><b>{site.up} de {site.total} ok</b></div>
      {site.problems > 0 && <div className="tip-row"><span>Com problema</span><b className="tone-text-down">{site.problems}</b></div>}
      {site.unreachable > 0 && <div className="tip-row"><span>Sem acesso</span><b className="tone-text-unknown">{site.unreachable}</b></div>}
    </div>
  );
}

/**
 * Contorno dos estados (arquivo local em /geo/brasil-uf.json). Fica por cima do mapa de fundo
 * e garante uma referência geográfica mesmo se a TV não conseguir baixar o mapa da internet.
 */
function StateOutlines() {
  const [data, setData] = useState<FeatureCollection | null>(null);
  useEffect(() => {
    let alive = true;
    fetch('/geo/brasil-uf.json')
      .then((r) => (r.ok ? r.json() : null))
      .then((d) => { if (alive && d) setData(d as FeatureCollection); })
      .catch(() => undefined);
    return () => { alive = false; };
  }, []);
  if (!data) return null;
  return (
    <Pane name="uf" style={{ zIndex: 350 }}>
      <GeoJSON
        data={data}
        interactive={false}
        style={() => ({ color: '#33476b', weight: 1, fillColor: '#16213a', fillOpacity: 0.45 })}
      />
    </Pane>
  );
}

/** Ajusta o zoom para mostrar todas as unidades; refaz só quando o conjunto de coordenadas muda. */
function FitToSites({ sites }: { sites: Located[] }) {
  const map = useMap();
  const key = sites.map((s) => `${s.lat.toFixed(4)},${s.lon.toFixed(4)}`).sort().join('|');

  useEffect(() => {
    if (sites.length === 0) return;
    if (sites.length === 1) {
      map.setView([sites[0].lat, sites[0].lon], 10);
      return;
    }
    map.fitBounds(L.latLngBounds(sites.map((s) => [s.lat, s.lon] as [number, number])), { padding: [48, 48], maxZoom: 11 });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [map, key]);

  // Recalcula o tamanho quando o contêiner muda (ex.: TV liga, janela redimensiona).
  useEffect(() => {
    const el = map.getContainer();
    const ro = new ResizeObserver(() => map.invalidateSize());
    ro.observe(el);
    return () => ro.disconnect();
  }, [map]);

  return null;
}

function MapLegend() {
  return (
    <div className="map-legend">
      <span><i style={{ background: TONE_COLORS.ok }} /> Ok</span>
      <span><i style={{ background: TONE_COLORS.warn }} /> Com problema</span>
      <span><i style={{ background: TONE_COLORS.down }} /> Link fora</span>
      <span><i style={{ background: TONE_COLORS.unknown }} /> Sem dados</span>
    </div>
  );
}

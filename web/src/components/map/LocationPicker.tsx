// Mini-mapa para escolher a localização de uma unidade (clique define lat/lon).
import { useEffect } from 'react';
import { CircleMarker, MapContainer, TileLayer, useMap, useMapEvents } from 'react-leaflet';
import { LIGHT_TILES, DEFAULT_CENTER, DEFAULT_ZOOM, TILE_ATTRIBUTION, TILE_REFERRER_POLICY } from './tiles';
import { StateOutlines } from '../dashboard/NetworkMap';

interface Props {
  lat: number | null;
  lon: number | null;
  onPick: (lat: number, lon: number) => void;
}

export function LocationPicker({ lat, lon, onPick }: Props) {
  const has = lat != null && lon != null;
  return (
    <div className="location-picker">
      <MapContainer center={has ? [lat!, lon!] : DEFAULT_CENTER} zoom={has ? 13 : DEFAULT_ZOOM} className="picker-map">
        <TileLayer url={LIGHT_TILES} attribution={TILE_ATTRIBUTION} referrerPolicy={TILE_REFERRER_POLICY} maxZoom={19} className="base-tiles" />
        {/* Contorno dos estados (local): referência mesmo se o mapa de fundo não carregar. */}
        <StateOutlines />
        <ClickHandler onPick={onPick} />
        <Recenter lat={lat} lon={lon} />
        {has && (
          <CircleMarker center={[lat!, lon!]} radius={9} pathOptions={{ color: '#ffffff', weight: 2.5, fillColor: '#007aff', fillOpacity: 1 }} />
        )}
      </MapContainer>
      {!has && <div className="picker-hint" aria-hidden><span>Clique no mapa para marcar a filial</span></div>}
      <small className="help">{has ? 'Clique em outro ponto para ajustar a posição.' : 'Clique no mapa para marcar onde fica a filial.'}</small>
    </div>
  );
}

function ClickHandler({ onPick }: { onPick: (lat: number, lon: number) => void }) {
  useMapEvents({ click: (e) => onPick(round(e.latlng.lat), round(e.latlng.lng)) });
  return null;
}

/** Centraliza quando a posição muda por fora (ex.: resultado do "Localizar"). */
function Recenter({ lat, lon }: { lat: number | null; lon: number | null }) {
  const map = useMap();
  useEffect(() => {
    if (lat == null || lon == null) return;
    if (!map.getBounds().pad(-0.2).contains([lat, lon])) map.setView([lat, lon], Math.max(map.getZoom(), 13));
  }, [lat, lon, map]);
  useEffect(() => {
    const t = window.setTimeout(() => map.invalidateSize(), 250); // drawer animando
    return () => window.clearTimeout(t);
  }, [map]);
  return null;
}

const round = (n: number) => Math.round(n * 1e6) / 1e6;

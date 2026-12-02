import type { LatLngTuple } from 'leaflet';

/** Mapa de fundo claro (CARTO Positron). */
export const LIGHT_TILES = 'https://{s}.basemaps.cartocdn.com/light_all/{z}/{x}/{y}{r}.png';
export const TILE_ATTRIBUTION = '© OpenStreetMap © CARTO';
/** Centro padrão: Nordeste do Brasil. */
export const DEFAULT_CENTER: LatLngTuple = [-7.5, -38.5];
export const DEFAULT_ZOOM = 6;

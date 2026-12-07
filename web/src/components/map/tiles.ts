import type { LatLngTuple } from 'leaflet';

/**
 * Mapa de fundo: OpenStreetMap (sem chave de API). A CARTO passou a exigir chave e mostrava
 * "API KEY REQUIRED" por cima do mapa. A política de uso do OSM pede o Referer: a página manda
 * "no-referrer", então as imagens do mapa usam a política própria abaixo (só a origem é enviada).
 */
export const LIGHT_TILES = 'https://tile.openstreetmap.org/{z}/{x}/{y}.png';
export const TILE_ATTRIBUTION = '© <a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noreferrer">OpenStreetMap</a>';
export const TILE_REFERRER_POLICY = 'strict-origin-when-cross-origin' as const;
/** Centro padrão: Nordeste do Brasil. */
export const DEFAULT_CENTER: LatLngTuple = [-7.5, -38.5];
export const DEFAULT_ZOOM = 6;

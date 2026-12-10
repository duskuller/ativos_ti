// Plano B da busca de endereço: o próprio navegador consulta o OpenStreetMap (Nominatim).
// Usado quando o servidor não alcança o OpenStreetMap (firewall/proxy) e só conseguiu o centro da cidade.
// O navegador da TI normalmente alcança (é de onde vêm os quadros do mapa).
import type { CepInfo, GeocodeResult } from '../api';

export type GeoQuery = string | { street: string; city: string; state: string };

export async function browserGeocode(q: GeoQuery): Promise<GeocodeResult[]> {
  const params = new URLSearchParams({ format: 'json', limit: '5', countrycodes: 'br', addressdetails: '1' });
  if (typeof q === 'string') params.set('q', q);
  else { params.set('street', q.street); params.set('city', q.city); params.set('state', q.state); params.set('country', 'Brasil'); }
  const ctrl = new AbortController();
  const timer = window.setTimeout(() => ctrl.abort(), 6000);
  try {
    // A política do Nominatim pede identificação: manda só a origem (o domínio do sistema), nada da página.
    const res = await fetch(`https://nominatim.openstreetmap.org/search?${params}`, {
      signal: ctrl.signal, referrerPolicy: 'origin', credentials: 'omit', headers: { 'Accept-Language': 'pt-BR' },
    });
    if (!res.ok) return [];
    const arr = (await res.json()) as NominatimItem[];
    return arr.filter((n) => n && n.lat && n.lon).map((n) => {
      const a = n.address ?? {};
      const iso = a['ISO3166-2-lvl4'];
      return {
        label: n.display_name, lat: Number(n.lat), lon: Number(n.lon),
        city: a.city ?? a.town ?? a.municipality ?? a.village ?? null,
        state: iso && /^BR-[A-Z]{2}$/i.test(iso) ? iso.slice(3).toUpperCase() : null,
      };
    }).filter((r) => Number.isFinite(r.lat) && Number.isFinite(r.lon));
  } catch {
    return [];
  } finally {
    window.clearTimeout(timer);
  }
}

interface NominatimItem {
  display_name: string; lat: string; lon: string;
  address?: { city?: string; town?: string; municipality?: string; village?: string; 'ISO3166-2-lvl4'?: string };
}

/** CEP pelo navegador (ViaCEP aceita chamadas do navegador). null = não encontrado ou sem acesso. */
export async function browserCep(digits: string): Promise<CepInfo | null> {
  const ctrl = new AbortController();
  const timer = window.setTimeout(() => ctrl.abort(), 6000);
  try {
    const res = await fetch(`https://viacep.com.br/ws/${encodeURIComponent(digits)}/json/`, { signal: ctrl.signal, referrerPolicy: 'no-referrer', credentials: 'omit' });
    if (!res.ok) return null;
    const v = (await res.json()) as { erro?: unknown; logradouro?: string; bairro?: string; localidade?: string; uf?: string; ibge?: string };
    if (v.erro || !v.localidade || !v.uf || v.uf.length !== 2) return null;
    return {
      cep: `${digits.slice(0, 5)}-${digits.slice(5)}`, street: v.logradouro?.trim() || null, district: v.bairro?.trim() || null,
      city: v.localidade.trim(), state: v.uf.toUpperCase(), ibge: v.ibge || null,
    };
  } catch {
    return null;
  } finally {
    window.clearTimeout(timer);
  }
}

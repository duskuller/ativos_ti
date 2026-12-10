// Tema claro/escuro: escolhido no botão do canto superior direito e guardado neste navegador.
export type Theme = 'light' | 'dark';
const KEY = 'ativosti.theme';

export function savedTheme(): Theme {
  try { return localStorage.getItem(KEY) === 'dark' ? 'dark' : 'light'; } catch { return 'light'; }
}

export function applyTheme(t: Theme) {
  if (t === 'dark') document.documentElement.dataset.theme = 'dark';
  else delete document.documentElement.dataset.theme;
}

export function saveTheme(t: Theme) {
  applyTheme(t);
  try { localStorage.setItem(KEY, t); } catch { /* navegador sem armazenamento: vale só até recarregar */ }
}

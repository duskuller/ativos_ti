// Botão fixo no canto superior direito: alterna entre modo claro e modo escuro.
import { useState } from 'react';
import { savedTheme, saveTheme, type Theme } from '../lib/theme';
import { Icon } from './Icon';

export function ThemeToggle({ floating = false }: { floating?: boolean }) {
  const [theme, setTheme] = useState<Theme>(savedTheme);
  const next: Theme = theme === 'dark' ? 'light' : 'dark';
  const label = next === 'dark' ? 'Mudar para o modo escuro' : 'Mudar para o modo claro';
  return (
    <button type="button" className={`theme-toggle${floating ? ' floating' : ''}`} title={label} aria-label={label}
      onClick={() => { saveTheme(next); setTheme(next); }}>
      <Icon name={theme === 'dark' ? 'sun' : 'moon'} size={18} />
    </button>
  );
}

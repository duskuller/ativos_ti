import { useEffect } from 'react';

/** Esconde o cursor do mouse após `ms` sem movimento (modo TV). */
export function useIdleCursor(ms = 3000) {
  useEffect(() => {
    let timer = 0;
    const hide = () => document.body.classList.add('cursor-hidden');
    const show = () => {
      document.body.classList.remove('cursor-hidden');
      window.clearTimeout(timer);
      timer = window.setTimeout(hide, ms);
    };
    show();
    window.addEventListener('mousemove', show);
    window.addEventListener('mousedown', show);
    return () => {
      window.clearTimeout(timer);
      window.removeEventListener('mousemove', show);
      window.removeEventListener('mousedown', show);
      document.body.classList.remove('cursor-hidden');
    };
  }, [ms]);
}

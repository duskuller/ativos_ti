import { useEffect, type RefObject } from 'react';

/**
 * Rolagem automática lenta de uma lista que não cabe (modo TV):
 * desce ~20 px/s, pausa no fim, volta ao topo e pausa de novo.
 */
export function useAutoScroll(ref: RefObject<HTMLElement>, enabled: boolean) {
  useEffect(() => {
    const el = ref.current;
    if (!el || !enabled) return;
    const PAUSE = 4000;
    let pauseUntil = performance.now() + PAUSE;
    let resetAt = 0;
    let last = performance.now();
    let pos = 0;
    let raf = 0;
    const step = (t: number) => {
      const dt = t - last;
      last = t;
      const max = el.scrollHeight - el.clientHeight;
      if (resetAt && t >= resetAt) {
        resetAt = 0;
        pos = 0;
        el.scrollTop = 0;
        pauseUntil = t + PAUSE;
      } else if (max > 2 && t > pauseUntil && !resetAt) {
        pos = Math.min(max, pos + (dt / 1000) * 20);
        el.scrollTop = pos;
        if (pos >= max) resetAt = t + PAUSE;
      }
      raf = requestAnimationFrame(step);
    };
    raf = requestAnimationFrame(step);
    return () => cancelAnimationFrame(raf);
  }, [ref, enabled]);
}

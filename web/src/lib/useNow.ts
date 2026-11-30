import { useEffect, useState } from 'react';

/** Retorna Date.now() atualizado a cada `intervalMs` (para relógios e "há N min"). */
export function useNow(intervalMs = 15000): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const id = window.setInterval(() => setNow(Date.now()), intervalMs);
    return () => window.clearInterval(id);
  }, [intervalMs]);
  return now;
}

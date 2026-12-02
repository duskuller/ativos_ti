// Cliente HTTP genérico: cookies de sessão, JSON e tratamento de 401.

export class ApiError extends Error {
  constructor(public status: number, message: string) {
    super(message);
  }
}

type UnauthorizedHandler = () => void;
let onUnauthorized: UnauthorizedHandler | null = null;

/** Registrado pelo App: chamado quando uma rota de admin recebe 401 (sessão expirada). */
export function setUnauthorizedHandler(handler: UnauthorizedHandler | null) {
  onUnauthorized = handler;
}

interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  body?: unknown;
  /** Se true, um 401 não dispara o redirecionamento global para o login. */
  silent401?: boolean;
}

export async function request<T>(url: string, opts: RequestOptions = {}): Promise<T> {
  // FormData (upload): o navegador define o Content-Type multipart sozinho.
  const isForm = typeof FormData !== 'undefined' && opts.body instanceof FormData;
  const res = await fetch(url, {
    method: opts.method ?? 'GET',
    credentials: 'include',
    headers: opts.body !== undefined && !isForm ? { 'Content-Type': 'application/json', Accept: 'application/json' } : { Accept: 'application/json' },
    body: opts.body === undefined ? undefined : isForm ? (opts.body as FormData) : JSON.stringify(opts.body),
  });

  if (res.status === 401) {
    if (!opts.silent401) onUnauthorized?.();
    throw new ApiError(401, 'Sessão expirada. Entre novamente.');
  }
  if (!res.ok) {
    throw new ApiError(res.status, await readError(res));
  }
  if (res.status === 204) return undefined as T;
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

async function readError(res: Response): Promise<string> {
  try {
    const text = await res.text();
    if (!text) return `Erro ${res.status}`;
    try {
      const json = JSON.parse(text);
      // ProblemDetails do ASP.NET Core ou { error } / { message }
      if (json.errors && typeof json.errors === 'object') {
        const first = Object.values(json.errors as Record<string, string[]>)[0];
        if (Array.isArray(first) && first.length) return String(first[0]);
      }
      return json.detail || json.title || json.error || json.message || `Erro ${res.status}`;
    } catch {
      return text.length < 300 ? text : `Erro ${res.status}`;
    }
  } catch {
    return `Erro ${res.status}`;
  }
}

export function errorMessage(e: unknown): string {
  if (e instanceof Error) return e.message;
  return String(e);
}

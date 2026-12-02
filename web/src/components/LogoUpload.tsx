// Configurações → Empresa: enviar/remover o logotipo (PNG, JPG ou WebP até 512 KB).
import { useRef, useState } from 'react';
import { api, errorMessage } from '../api';
import { BrandMark, useBranding } from '../lib/branding';
import { Icon } from './Icon';

const MAX = 512 * 1024;
const TYPES = ['image/png', 'image/jpeg', 'image/webp'];

export function LogoUpload() {
  const brand = useBranding();
  const input = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [msg, setMsg] = useState<string | null>(null);

  async function pick(file: File | undefined) {
    if (!file) return;
    setError(null); setMsg(null);
    if (!TYPES.includes(file.type)) { setError('Use uma imagem PNG, JPG ou WebP.'); return; }
    if (file.size > MAX) { setError('A imagem deve ter no máximo 512 KB.'); return; }
    setBusy(true);
    try {
      await api.branding.upload(file);
      await brand.refresh();
      setMsg('Logotipo atualizado. O painel e a TV passam a mostrá-lo em até 1 minuto.');
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
      if (input.current) input.current.value = '';
    }
  }

  async function remove() {
    setBusy(true); setError(null); setMsg(null);
    try {
      await api.branding.removeLogo();
      await brand.refresh();
      setMsg('Logotipo removido. Voltou a marca padrão do Ativos TI.');
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="logo-upload">
      <span className="logo-upload-label">Logotipo</span>
      <div className="logo-upload-row">
        <div className="logo-preview" aria-label="Pré-visualização do logotipo"><BrandMark size={56} /></div>
        <div className="logo-upload-body">
          <div className="btn-row" style={{ marginTop: 0 }}>
            <button type="button" className="btn btn-secondary" onClick={() => input.current?.click()} disabled={busy}>
              <Icon name="upload" size={15} /> {brand.logoVersion != null ? 'Trocar imagem' : 'Enviar imagem'}
            </button>
            {brand.logoVersion != null && (
              <button type="button" className="btn btn-danger-ghost" onClick={remove} disabled={busy}><Icon name="trash" size={15} /> Remover</button>
            )}
          </div>
          <small className="help">PNG, JPG ou WebP, até 512 KB. Aparece no painel, na TV, no menu e na tela de entrada. Fundo transparente fica melhor.</small>
          <input ref={input} type="file" accept="image/png,image/jpeg,image/webp" hidden onChange={(e) => pick(e.target.files?.[0])} aria-label="Arquivo do logotipo" />
          {error && <div className="inline-error" role="alert">{error}</div>}
          {msg && <div className="small ok-text" role="status">{msg}</div>}
        </div>
      </div>
    </div>
  );
}

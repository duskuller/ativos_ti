// Lista de tipos padrão + grupos da empresa. Valor: o tipo ("Desktop") ou "g:<id do grupo>".
import { CATEGORY_LABELS, CATEGORY_ORDER } from '../lib/labels';

export function TypePicker({ value, onChange, groups, placeholder, label }: {
  value: string; onChange: (v: string) => void; groups: { id: string; name: string }[]; placeholder?: string; label: string;
}) {
  const types = CATEGORY_ORDER.map((c) => <option key={c} value={c}>{CATEGORY_LABELS[c]}</option>);
  return (
    <select value={value} onChange={(e) => onChange(e.target.value)} aria-label={label}>
      {placeholder !== undefined && <option value="">{placeholder}</option>}
      {groups.length > 0 ? (
        <>
          <optgroup label="Tipos">{types}</optgroup>
          <optgroup label="Grupos da empresa">{groups.map((g) => <option key={g.id} value={`g:${g.id}`}>{g.name}</option>)}</optgroup>
        </>
      ) : types}
    </select>
  );
}

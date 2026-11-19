import { useId, useState, type ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import { useDebounced } from "../components/AddressInput";

import { t } from "../i18n";
interface Base { label: string; disabled?: boolean; wide?: boolean; hint?: string }

function Wrap({ label, wide, hint, id, children }: Base & { id: string; children: ReactNode }) {
  return (
    <div className={`field${wide ? " wide" : ""}`}>
      <label htmlFor={id}>{label}</label>
      {children}
      {hint && <span className="muted small">{hint}</span>}
    </div>
  );
}

export function TextField(p: Base & {
  value: string | null; onChange: (v: string) => void; type?: string; required?: boolean; maxLength?: number; placeholder?: string;
  autoComplete?: string;
}) {
  const id = useId();
  return (
    <Wrap {...p} id={id}>
      <input id={id} type={p.type ?? "text"} value={p.value ?? ""} onChange={e => p.onChange(e.target.value)} disabled={p.disabled}
        required={p.required} maxLength={p.maxLength} placeholder={p.placeholder} autoComplete={p.autoComplete ?? "off"} />
    </Wrap>
  );
}

export function TextAreaField(p: Base & { value: string | null; onChange: (v: string) => void; rows?: number }) {
  const id = useId();
  return (
    <Wrap {...p} id={id} wide>
      <textarea id={id} rows={p.rows ?? 2} value={p.value ?? ""} onChange={e => p.onChange(e.target.value)} disabled={p.disabled} />
    </Wrap>
  );
}

/** Number input; empty = null. */
export function NumberField(p: Base & { value: number | null; onChange: (v: number | null) => void; step?: number; min?: number; max?: number; required?: boolean }) {
  const id = useId();
  return (
    <Wrap {...p} id={id}>
      <input id={id} type="number" inputMode="decimal" value={p.value ?? ""} step={p.step ?? 1} min={p.min} max={p.max}
        required={p.required} disabled={p.disabled}
        onChange={e => p.onChange(e.target.value === "" ? null : Number(e.target.value))} />
    </Wrap>
  );
}

export function DateField(p: Base & { value: string | null; onChange: (v: string | null) => void; required?: boolean }) {
  const id = useId();
  return (
    <Wrap {...p} id={id}>
      <input id={id} type="date" value={p.value ?? ""} required={p.required} disabled={p.disabled}
        onChange={e => p.onChange(e.target.value || null)} />
    </Wrap>
  );
}

export function CheckField(p: { label: string; checked: boolean; onChange: (v: boolean) => void; disabled?: boolean }) {
  return (
    <label className="check field-check">
      <input type="checkbox" checked={p.checked} onChange={e => p.onChange(e.target.checked)} disabled={p.disabled} /> {p.label}
    </label>
  );
}

export function SelectField<V extends string | number>(p: Base & {
  value: V | null; onChange: (v: V | null) => void; options: [V, string][]; empty?: string; required?: boolean;
}) {
  const id = useId();
  return (
    <Wrap {...p} id={id}>
      <select id={id} value={p.value ?? ""} disabled={p.disabled} required={p.required}
        onChange={e => {
          const raw = e.target.value;
          const hit = p.options.find(([v]) => String(v) === raw);
          p.onChange(hit ? hit[0] : null);
        }}>
        {(p.empty !== undefined || p.value == null) && <option value="">{p.empty ?? "—"}</option>}
        {p.options.map(([v, label]) => <option key={String(v)} value={String(v)}>{label}</option>)}
      </select>
    </Wrap>
  );
}

export interface Picked { id: number; name: string }

/**
 * Search-as-you-type picker for a related record (company, client, vehicle).
 * `search` builds the list URL from the typed text; `toPicked` turns a row into id + display name.
 */
export function EntityPicker<T>(p: Base & {
  value: Picked | null; onChange: (v: Picked | null) => void;
  search: (text: string) => string; toPicked: (row: T) => Picked; placeholder?: string;
}) {
  const id = useId();
  const [text, setText] = useState("");
  const [open, setOpen] = useState(false);
  const debounced = useDebounced(text.trim(), 250);
  const q = useQuery({
    queryKey: ["admin", "pick", p.search(debounced)],
    queryFn: async () => {
      const data = await api<T[] | { items: T[] }>(p.search(debounced));
      return (Array.isArray(data) ? data : data.items).map(p.toPicked);
    },
    enabled: open,
    staleTime: 30000,
  });

  if (p.value && !open) {
    return (
      <Wrap {...p} id={id}>
        <div className="picked">
          <span id={id}>{p.value.name}</span>
          {!p.disabled && <>
            <button type="button" className="link" onClick={() => { setText(""); setOpen(true); }}>{t("Change")}</button>
            <button type="button" className="link" onClick={() => p.onChange(null)}>{t("Clear")}</button>
          </>}
        </div>
      </Wrap>
    );
  }
  return (
    <Wrap {...p} id={id}>
      <div className="picker">
        <input id={id} value={text} placeholder={p.placeholder ?? t("Search…")} disabled={p.disabled} autoComplete="off"
          onChange={e => { setText(e.target.value); setOpen(true); }} onFocus={() => setOpen(true)}
          onBlur={() => setTimeout(() => setOpen(false), 150)} />
        {open && (q.data?.length ?? 0) > 0 && (
          <ul className="suggestions">
            {q.data!.slice(0, 10).map(o => (
              <li key={o.id} onMouseDown={e => { e.preventDefault(); p.onChange(o); setOpen(false); setText(""); }}>{o.name}</li>
            ))}
          </ul>
        )}
      </div>
    </Wrap>
  );
}

/** Save / delete row at the bottom of a form. */
export function FormActions({ canWrite, busy, isNew, onDelete, deleteLabel, children }: {
  canWrite: boolean; busy: boolean; isNew: boolean; onDelete?: () => void; deleteLabel?: string; children?: ReactNode;
}) {
  if (!canWrite) return <p className="muted small readonly-note">{t("Read only — your role can't change this.")}</p>;
  return (
    <div className="actions wrap form-actions">
      <button className="primary" disabled={busy}>{busy ? t("Saving…") : isNew ? t("Create") : t("Save")}</button>
      {children}
      {!isNew && onDelete && <button type="button" className="danger" disabled={busy} onClick={onDelete}>{deleteLabel ?? t("Delete")}</button>}
    </div>
  );
}

export const confirmDelete = (what: string) => window.confirm(t("Delete {what}? This can't be undone.", { what }));

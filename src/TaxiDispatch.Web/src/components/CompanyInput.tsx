import { useEffect, useMemo, useRef, useState } from "react";
import type { PartnerCompany } from "../api/types";

import { t } from "../i18n";
interface Props {
  companies: PartnerCompany[];       // external partner companies
  selectedId: number | null;
  selectedName: string;              // shown when the selected company isn't in the list (e.g. an internal one)
  onChoose: (id: number | null) => void;
}

const label = (c: PartnerCompany) => (c.shortName ? `${c.name} (${c.shortName})` : c.name);
const MAX = 8;

/**
 * Company field that suggests partner companies while typing (name or short name, any part of it).
 * Arrow keys + Enter or a click choose; × or clearing the text = private ride. Leaving the field without choosing
 * puts back the current company.
 */
export function CompanyInput({ companies, selectedId, selectedName, onChoose }: Props) {
  const selected = companies.find(c => c.id === selectedId);
  const currentText = selected ? label(selected) : selectedId != null ? selectedName || t("Company #{id}", { id: selectedId }) : "";
  const [text, setText] = useState(currentText);
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);

  // follow changes from outside (phone lookup, "Not this caller")
  useEffect(() => { setText(currentText); }, [currentText]);

  const needle = text.trim().toLowerCase();
  const typing = text !== currentText;
  const hits = useMemo(() => (typing && needle
    ? companies.filter(c => c.name.toLowerCase().includes(needle) || (c.shortName ?? "").toLowerCase().includes(needle))
    : companies).slice(0, MAX), [companies, needle, typing]);

  function choose(c: PartnerCompany | null) {
    onChoose(c?.id ?? null);
    setText(c ? label(c) : "");
    setOpen(false);
  }

  // leave() runs 150 ms after blur (so a click on a suggestion or × lands first): read the latest values, not the
  // ones from the render that scheduled it
  const latest = useRef({ text, currentText, selectedId });
  latest.current = { text, currentText, selectedId };

  function leave() {
    setOpen(false);
    const now = latest.current;
    if (!now.text.trim()) { if (now.selectedId != null) choose(null); }
    else setText(now.currentText); // typed something but didn't choose: keep the current company
  }

  return (
    <div className="field company-input">
      <label htmlFor="company">{t("Company")}</label>
      <div className="address-row">
        <input id="company" value={text} placeholder={t("Private — type a company name")} autoComplete="off"
          role="combobox" aria-expanded={open && hits.length > 0} aria-controls="company-list"
          onChange={e => { setText(e.target.value); setOpen(true); setActive(0); }}
          // select the current name so typing replaces it (after the click, which would otherwise place the cursor)
          onFocus={e => { setOpen(true); const input = e.target; setTimeout(() => input.select(), 0); }}
          onBlur={() => setTimeout(leave, 150)}
          onKeyDown={e => {
            if (e.key === "ArrowDown") { e.preventDefault(); setOpen(true); setActive(a => Math.min(a + 1, hits.length - 1)); }
            if (e.key === "ArrowUp") { e.preventDefault(); setActive(a => Math.max(a - 1, 0)); }
            if (e.key === "Enter" && open && hits.length) { e.preventDefault(); choose(hits[active]); }
            if (e.key === "Escape") { setOpen(false); setText(currentText); }
          }} />
        {selectedId != null && (
          <button type="button" className="map-pick" title={t("No company (private ride)")} aria-label={t("Clear company")}
            onClick={() => choose(null)}>×</button>
        )}
      </div>
      {open && hits.length > 0 && (
        <ul className="suggestions" id="company-list" role="listbox">
          {hits.map((c, i) => (
            <li key={c.id} role="option" aria-selected={i === active} className={i === active ? "active" : ""}
              onMouseDown={e => { e.preventDefault(); choose(c); }}>
              {c.name}{c.shortName && <span className="muted"> · {c.shortName}</span>}
              {c.discountPercent ? <span className="muted small"> · −{c.discountPercent}%</span> : null}
            </li>
          ))}
        </ul>
      )}
      {open && typing && needle && hits.length === 0 && <p className="muted small">{t("No partner company matches “{text}”.", { text: text.trim() })}</p>}
    </div>
  );
}

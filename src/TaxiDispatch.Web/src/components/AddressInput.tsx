import { useEffect, useId, useState, type ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, q } from "../api/client";
import type { GeoPlace } from "../api/types";

import { t } from "../i18n";
/** An address as typed; lat/lng set once picked from the list or the map (else the API geocodes it on save). */
export interface Addr { text: string; lat: number | null; lng: number | null }
export const emptyAddr: Addr = { text: "", lat: null, lng: null };

export function useDebounced<T>(value: T, ms: number) {
  const [v, setV] = useState(value);
  useEffect(() => { const tItem = setTimeout(() => setV(value), ms); return () => clearTimeout(tItem); }, [value, ms]);
  return v;
}

const ADMIN_PART = /^(Slovenija|Slovenia|Četrtna skupnost|Upravna enota|Mestna občina|Občina|\d{4}$)/i;

/**
 * Nominatim names are long: "5, Tebačka ulica, Koseze, Četrtna skupnost Šiška, Ljubljana, Upravna enota Ljubljana, 1000, Slovenija"
 * → "Tebačka ulica 5, Koseze, Ljubljana" (house number after the street, districts / postcode / country left out).
 */
export function shortPlace(name: string) {
  const parts = name.split(",").map(p => p.trim()).filter(p => p && !ADMIN_PART.test(p));
  if (parts.length > 1 && /^\d+[a-z]?$/i.test(parts[0])) parts.splice(0, 2, `${parts[1]} ${parts[0]}`);
  return parts.join(", ");
}

/** Saved places (POIs) keep their own title; map addresses are shortened. */
export const placeLabel = (p: GeoPlace) => (p.category === "poi" ? p.displayName : shortPlace(p.displayName));

interface Props {
  label: string;
  value: Addr;
  onChange: (a: Addr) => void;
  /** Left out = no 📍 button (no map to pick on). */
  onPickOnMap?: () => void;
  picking?: boolean;
  required?: boolean;
  autoFocus?: boolean;
  /** Shown at the right end of the label line (e.g. "+ Add stop"). */
  labelExtra?: ReactNode;
  /** Extra stop: one compact line "① [address] 📍 ×", the label only for screen readers. */
  stopNumber?: number;
  onRemove?: () => void;
}

export function AddressInput({ label, value, onChange, onPickOnMap, picking, required, autoFocus, labelExtra, stopNumber, onRemove }: Props) {
  const id = useId();
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  const text = useDebounced(value.text.trim(), 300);
  const search = useQuery({
    queryKey: ["geo-search", text],
    queryFn: () => api<GeoPlace[]>(`/api/geo/search?${q({ q: text, limit: 6 })}`),
    enabled: open && text.length >= 3 && value.lat == null,
    staleTime: 300000,
  });
  const hits = open && value.lat == null ? search.data ?? [] : [];

  const choose = (p: GeoPlace) => {
    onChange({ text: placeLabel(p), lat: p.lat, lng: p.lng });
    setOpen(false);
  };

  return (
    <div className={`field address${stopNumber != null ? " stop-row" : ""}`}>
      {stopNumber == null && (
        <label htmlFor={id}>
          <span>{label}{value.lat != null && <span className="located" title={t("Location known")}>●</span>}</span>
          {labelExtra}
        </label>
      )}
      <div className="address-row">
        {stopNumber != null && (
          <label htmlFor={id} className={`stop-num${value.lat != null ? " located" : ""}`} title={label}>{stopNumber}</label>
        )}
        <input id={id} value={value.text} required={required} autoFocus={autoFocus} autoComplete="off"
          role="combobox" aria-expanded={hits.length > 0} aria-controls={`${id}-list`}
          onChange={e => { onChange({ text: e.target.value, lat: null, lng: null }); setOpen(true); setActive(0); }}
          onFocus={() => setOpen(true)}
          onBlur={() => setTimeout(() => setOpen(false), 150)}
          onKeyDown={e => {
            if (!hits.length) return;
            if (e.key === "ArrowDown") { e.preventDefault(); setActive(a => Math.min(a + 1, hits.length - 1)); }
            if (e.key === "ArrowUp") { e.preventDefault(); setActive(a => Math.max(a - 1, 0)); }
            if (e.key === "Enter") { e.preventDefault(); choose(hits[active]); }
            if (e.key === "Escape") setOpen(false);
          }} />
        {onPickOnMap && <button type="button" className={`map-pick${picking ? " active" : ""}`} onClick={onPickOnMap} title={t("Pick on the map")}>📍</button>}
        {onRemove && <button type="button" className="map-pick" onClick={onRemove} title={t("Remove stop")} aria-label={t("Remove stop")}>×</button>}
      </div>
      {hits.length > 0 && (
        <ul className="suggestions" id={`${id}-list`} role="listbox">
          {hits.map((p, i) => (
            <li key={`${i}-${p.lat},${p.lng}`} role="option" aria-selected={i === active} className={i === active ? "active" : ""}
              onMouseDown={e => { e.preventDefault(); choose(p); }}>
              {p.category === "poi" && <span className="poi-mark" title={t("Saved place")}>★ </span>}{placeLabel(p)}</li>
          ))}
        </ul>
      )}
    </div>
  );
}

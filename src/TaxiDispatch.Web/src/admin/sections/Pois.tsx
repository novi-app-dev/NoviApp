import { useEffect, type FormEvent } from "react";
import L from "leaflet";
import { MapContainer, Marker, TileLayer, useMap, useMapEvents } from "react-leaflet";
import { Split, type SectionProps } from "../Admin";
import { ListPane } from "../ListPane";
import { confirmDelete, FormActions, NumberField, TextField } from "../fields";
import { can, useForm, useOne, useWrite } from "../useCrud";
import { useMapConfig } from "../../api/hooks";
import { MapStart, useStartCenter } from "../../components/MapStart";
import { q } from "../../api/client";

import { t, locale } from "../../i18n";

export interface AdminPoi { id: number; title: string; lat: number; lng: number }
type PoiRequest = Omit<AdminPoi, "id">;

const PIN = L.divIcon({ className: "", html: '<div class="poi-pin">★</div>', iconSize: [26, 26], iconAnchor: [13, 13] });

/** Saved places (POIs) offered first in the order form's address suggestions. */
export function Pois({ sel, go }: SectionProps) {
  const one = useOne<AdminPoi>(typeof sel === "number" ? `/api/pois/${sel}` : null);
  const canWrite = can("supervisor");
  return (
    <Split missing={one.error} hint={t("Saved places are offered first in the order form's pickup and destination suggestions. Select one, or add a new one.")}
      list={<ListPane<AdminPoi> name="pois" searchPlaceholder={t("Name or address")}
        url={(search, _f, pageSize) => `/api/pois?${q({ search, pageSize })}`}
        row={p => ({ title: p.title, sub: `${p.lat.toFixed(5)}, ${p.lng.toFixed(5)}` })}
        getId={p => p.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t("New place")} />}>
      {sel === "new" && <PoiForm key="new" item={null} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
      {typeof sel === "number" && one.data &&
        <PoiForm key={one.data.id} item={one.data} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
    </Split>
  );
}

function PoiForm({ item: p, canWrite, onSaved, onDeleted }: {
  item: AdminPoi | null; canWrite: boolean; onSaved: (id: number) => void; onDeleted: () => void;
}) {
  const write = useWrite();
  const { values: v, set, setValues } = useForm({ title: p?.title ?? "", lat: p?.lat ?? null as number | null, lng: p?.lng ?? null as number | null });
  const tiles = useMapConfig();
  const startCenter = useStartCenter();
  const ro = !canWrite;
  const point: [number, number] | null = v.lat != null && v.lng != null ? [v.lat, v.lng] : null;
  const place = (lat: number, lng: number) => setValues(s => ({ ...s, lat: +lat.toFixed(7), lng: +lng.toFixed(7) }));

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (v.lat == null || v.lng == null) return;
    const body: PoiRequest = { title: v.title.trim(), lat: v.lat, lng: v.lng };
    try {
      if (p) await write.run(`/api/pois/${p.id}`, "PUT", body, t("Place saved"));
      else onSaved((await write.run<AdminPoi>("/api/pois", "POST", body, t("Place created"))).id);
    } catch { /* toast shown */ }
  }

  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{p ? p.title : t("New place")}</h2></div>
      <div className="form-grid">
        <TextField label={t("Name")} value={v.title} onChange={set("title")} required maxLength={200} disabled={ro}
          placeholder={t("e.g. URGENCA VHOD, Hotel Union")} />
        <NumberField label={t("Latitude")} value={v.lat} onChange={set("lat")} step={0.000001} min={-90} max={90} required disabled={ro} />
        <NumberField label={t("Longitude")} value={v.lng} onChange={set("lng")} step={0.000001} min={-180} max={180} required disabled={ro} />
      </div>
      <p className="muted small">{ro ? null : t("Click the map or drag the star to set the exact spot.")}</p>
      <MapContainer center={point ?? startCenter} zoom={point ? 17 : 13} className="poi-map">
        {!point && <MapStart />}
        {tiles.data && <TileLayer url={tiles.data.tileUrl} attribution={tiles.data.attribution} maxZoom={19} />}
        {!ro && <ClickToPlace onPlace={place} />}
        <FollowPoint point={point} />
        {point && (
          <Marker position={point} icon={PIN} draggable={!ro}
            eventHandlers={{ dragend: e => { const ll = (e.target as L.Marker).getLatLng(); place(ll.lat, ll.lng); } }} />
        )}
      </MapContainer>
      {point && <p className="muted small">{point[0].toLocaleString(locale(), { maximumFractionDigits: 6 })}, {point[1].toLocaleString(locale(), { maximumFractionDigits: 6 })}</p>}
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!p}
        onDelete={p ? () => confirmDelete(t("place {name}", { name: p.title }))
          && write.run(`/api/pois/${p.id}`, "DELETE", undefined, t("Place deleted")).then(onDeleted, () => {}) : undefined} />
    </form>
  );
}

function ClickToPlace({ onPlace }: { onPlace: (lat: number, lng: number) => void }) {
  useMapEvents({ click: e => onPlace(e.latlng.lat, e.latlng.lng) });
  return null;
}

/** Keeps the pin in view when the coordinates are typed in. */
function FollowPoint({ point }: { point: [number, number] | null }) {
  const map = useMap();
  const key = point ? `${point[0]},${point[1]}` : "";
  useEffect(() => {
    if (point && !map.getBounds().pad(-0.1).contains(point)) map.setView(point, Math.max(map.getZoom(), 16));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, map]);
  return null;
}

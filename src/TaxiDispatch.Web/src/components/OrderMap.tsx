import { t } from "../i18n";
import { useEffect, useRef } from "react";
import L from "leaflet";
import { MapContainer, Marker, Polyline, Popup, TileLayer, Tooltip, useMap, useMapEvents } from "react-leaflet";
import { useMapConfig } from "../api/hooks";
import { MapStart, useStartCenter } from "./MapStart";
import type { NearbyPlace, NearestUnit } from "../api/types";
import { useNearbyPlaces } from "./AddressInput";
import { metres } from "../format";
import { stopIcon, type LatLng } from "./DispatchMap";

interface Props {
  pickup: LatLng | null;
  destination: LatLng | null;
  stops: LatLng[];                    // located extra stops, in order (numbered markers)
  route: LatLng[] | null;             // pickup → stops → destination line (from the estimate)
  cars: NearestUnit[];                // nearest free cars that meet the special requests, fastest first
  likely: NearestUnit | null;         // the car that would most likely be assigned
  picking: boolean;                   // 📍 pressed: the next click sets the address
  onPick: (p: LatLng) => void;
  /** After a 📍 click on this map: the closest saved places in a popup at that point; choosing one sets the address. */
  places?: MapPlaces | null;
}

export interface MapPlaces { point: LatLng; onChoose: (p: NearbyPlace) => void; onClose: () => void }

/**
 * Small map in the order form: pickup (A), destination (B), the route, and the nearest suitable free cars.
 * While 📍 is pressed a click sets that address here (the map screen takes the click too).
 */
export function OrderMap({ pickup, destination, stops, route, cars, likely, picking, onPick, places }: Props) {
  const tiles = useMapConfig();
  const startCenter = useStartCenter();
  return (
    // MapContainer ignores className changes after mount, so the picking look sits on a wrapper
    <div className={`order-map-wrap${picking ? " picking" : ""}`}>
    <MapContainer center={pickup ?? startCenter} zoom={13} className="order-map" zoomControl={false} attributionControl={false}>
      {!pickup && <MapStart />}
      {tiles.data && <TileLayer url={tiles.data.tileUrl} maxZoom={19} />}
      <ClickPicker active={picking} onPick={onPick} />
      <SizeWatcher />
      {places && <NearbyPopup key={places.point.join(",")} {...places} />}
      <Fit points={[pickup, destination, ...stops, ...cars.map(c => [c.lat, c.lng] as LatLng)]} />
      {route && <Polyline positions={route} pathOptions={{ color: "#2563eb", weight: 5, opacity: .8 }} />}
      {pickup && cars.map(c => (
        <Polyline key={`l${c.feedId}`} positions={[[c.lat, c.lng], pickup]}
          pathOptions={c === likely ? { color: "#1f9d55", weight: 3, opacity: .9 } : { color: "#667085", weight: 2, opacity: .7, dashArray: "4 6" }} />
      ))}
      {cars.map(c => (
        <Marker key={c.feedId} position={[c.lat, c.lng]} icon={carIcon(c, c === likely)} zIndexOffset={c === likely ? 500 : 0} riseOnHover riseOffset={3000}>
          <Tooltip direction="top" offset={[0, -14]}>
            {c.title} · {c.vehicle.registration}{c.driver ? ` · ${c.driver.name}` : ` · ${t("no driver")}`}<br />
            {c.etaMin != null ? t("{n} min", { n: c.etaMin }) : "–"} · {c.distanceKm} km{c.byRoad ? "" : ` (${t("air")})`}
          </Tooltip>
        </Marker>
      ))}
      {pickup && <Marker position={pickup} icon={flag("A")} zIndexOffset={800} />}
      {destination && <Marker position={destination} icon={flag("B")} zIndexOffset={800} />}
      {stops.map((p, i) => <Marker key={`stop-${i}`} position={p} icon={stopIcon(i + 1)} zIndexOffset={700} />)}
    </MapContainer>
    </div>
  );
}

function ClickPicker({ active, onPick }: { active: boolean; onPick: (p: LatLng) => void }) {
  useMapEvents({ click: e => { if (active) onPick([e.latlng.lat, e.latlng.lng]); } });
  return null;
}

/** The map grows with the dialog: tell Leaflet when its box changes size. */
function SizeWatcher() {
  const map = useMap();
  useEffect(() => {
    const ro = new ResizeObserver(() => map.invalidateSize());
    ro.observe(map.getContainer());
    return () => ro.disconnect();
  }, [map]);
  return null;
}

/** Up to 5 saved places within 300 m of the click; nothing is shown when there are none (the street address stays). */
function NearbyPopup({ point, onChoose, onClose }: MapPlaces) {
  const nearby = useNearbyPlaces(point[0], point[1]);
  const first = useRef<HTMLButtonElement>(null);
  const list = nearby.data ?? [];
  useEffect(() => { if (list.length) first.current?.focus({ preventScroll: true }); }, [list.length]);
  if (!list.length) return null;
  return (
    <Popup position={point} className="nearby-popup" autoPanPadding={[16, 16]} eventHandlers={{ remove: onClose }}>
      <ul className="nearby-list"
        onKeyDown={e => {
          if (e.key !== "ArrowDown" && e.key !== "ArrowUp") return;
          e.preventDefault();
          const buttons = [...e.currentTarget.querySelectorAll("button")];
          const i = buttons.indexOf(document.activeElement as HTMLButtonElement);
          buttons[Math.max(0, Math.min(buttons.length - 1, i + (e.key === "ArrowDown" ? 1 : -1)))]?.focus();
        }}>
        {list.map((p, i) => (
          <li key={`${p.lat},${p.lng},${i}`}>
            <button type="button" ref={i === 0 ? first : undefined} onClick={() => onChoose(p)}>
              <span className="poi-mark" title={t("Saved place")}>★ </span>{p.displayName}
              <span className="distance"> · {metres(p.distanceM)}</span>
            </button>
          </li>
        ))}
      </ul>
    </Popup>
  );
}

/** Keeps pickup, destination and the cars in view whenever one of them changes noticeably. */
function Fit({ points }: { points: (LatLng | null)[] }) {
  const map = useMap();
  const pts = points.filter((p): p is LatLng => p != null);
  const key = pts.map(p => `${p[0].toFixed(3)},${p[1].toFixed(3)}`).join(";");
  useEffect(() => {
    map.invalidateSize();
    if (pts.length === 1) map.setView(pts[0], 15);
    else if (pts.length > 1) map.fitBounds(L.latLngBounds(pts), { padding: [24, 24], maxZoom: 15 });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, map]);
  return null;
}

const esc = (s: string) => s.replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]!));

function carIcon(c: NearestUnit, likely: boolean) {
  const heading = Math.round(c.heading / 5) * 5;
  return L.divIcon({
    className: "",
    iconSize: [34, 34], iconAnchor: [17, 17],
    html: `<div class="unit free${likely ? " likely" : ""}${c.driver ? "" : " nomatch"}">
      <svg viewBox="0 0 34 34" style="transform: rotate(${heading}deg)">
        <circle cx="17" cy="17" r="9" stroke="#fff" stroke-width="2"/>
        <path d="M17 2 L22 10 L12 10 Z" stroke="#fff" stroke-width="1"/>
      </svg><span>${likely ? "★ " : ""}${esc(c.title)}</span></div>`,
  });
}

const flags = new Map<string, L.DivIcon>();
function flag(letter: "A" | "B") {
  let icon = flags.get(letter);
  if (!icon) {
    icon = L.divIcon({ className: "", iconSize: [26, 26], iconAnchor: [13, 13], html: `<div class="flag ${letter}">${letter}</div>` });
    flags.set(letter, icon);
  }
  return icon;
}

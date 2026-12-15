import { useEffect, useMemo, useRef, useState } from "react";
import L from "leaflet";
import { MapContainer, Marker, Polyline, Popup, TileLayer, Tooltip, useMap, useMapEvents } from "react-leaflet";
import { StandLayer } from "./StandLayer";
import { HeatLayer, useHeatMap } from "./HeatLayer";
import { ClosestCarsPopup, useClosestCars } from "./ClosestCars";
import { HEAT_COLOURS } from "../heat";
import { RouteLayer, RoutePanel, useCarRoute, type RouteQuery } from "./RouteView";
import { api } from "../api/client";
import { useCategories, useRideStatuses, useRoute } from "../api/hooks";
import type { NearestUnit, Ride, RideStatusRow, Unit, UnitStatusName } from "../api/types";
import { rideStatusId, statusColors, statusName } from "./StatusBadge";
import { isUpcomingPrebooking, rideWho, time, UNIT_STATUSES, waitingSince, waitLabel, waitLevel } from "../format";
import { useQueryClient } from "@tanstack/react-query";
import { useToast } from "./Toast";

import { t } from "../i18n";
import { openMessages } from "./Messages";
export type LatLng = [number, number];

/** What the order form shows on the map while it is being filled in. */
export interface Draft {
  pickup: LatLng | null;
  destination: LatLng | null;
  /** Located extra stops, in order (optional: an older map window may not send them). */
  stops?: LatLng[];
  shape: LatLng[] | null;
}

const CENTER: LatLng = [46.0569, 14.5058];
const HIDDEN_KEY = "taxi.dispatch.hiddenStatuses";
const CATEGORY_KEY = "taxi.dispatch.mapCategory";
const HEAT_KEY = "taxi.dispatch.heatMap";

interface Props {
  units: Unit[];
  rides: Ride[];
  selected: Ride | undefined;
  nearest: NearestUnit[] | undefined;
  draft: Draft | null;
  picking: boolean;
  onPick: (p: LatLng) => void;
  onSelectRide: (id: number) => void;
}

export function DispatchMap({ units, rides, selected, nearest, draft, picking, onPick, onSelectRide }: Props) {
  const [tiles, setTiles] = useState<{ tileUrl: string; attribution: string } | null>(null);
  const [hidden, setHidden] = useState<Set<UnitStatusName>>(() => new Set(loadHidden()));
  const [search, setSearch] = useState("");
  // route view (one car, a period): panel open, popup request, what is shown, slider position
  const [routeOpen, setRouteOpen] = useState(false);
  const [routeRequest, setRouteRequest] = useState<{ car: string; n: number } | null>(null);
  const [routeQuery, setRouteQuery] = useState<RouteQuery | null>(null);
  const [playhead, setPlayhead] = useState<number | null>(null);
  const carRoute = useCarRoute(routeQuery);
  const routePoints = routeQuery ? carRoute.data : undefined;
  const showRouteOf = (car: string) => { setRouteOpen(true); setRouteRequest(r => ({ car, n: (r?.n ?? 0) + 1 })); };
  const closeRoute = () => { setRouteOpen(false); setRouteQuery(null); setRouteRequest(null); setPlayhead(null); };
  const categories = useCategories();
  const statuses = useRideStatuses();
  const [categoryId, setCategoryId] = useState<number | null>(() => {
    try { const v = Number(localStorage.getItem(CATEGORY_KEY)); return v > 0 ? v : null; } catch { return null; }
  });
  const pickCategory = (id: number | null) => {
    setCategoryId(id);
    try { id ? localStorage.setItem(CATEGORY_KEY, String(id)) : localStorage.removeItem(CATEGORY_KEY); } catch { /* ignore */ }
  };
  // busy areas (the drivers' heat map), shown or hidden per browser
  const [heatOn, setHeatOn] = useState(() => { try { return localStorage.getItem(HEAT_KEY) === "1"; } catch { return false; } });
  const toggleHeat = () => {
    const next = !heatOn;
    setHeatOn(next);
    try { next ? localStorage.setItem(HEAT_KEY, "1") : localStorage.removeItem(HEAT_KEY); } catch { /* ignore */ }
  };
  const heat = useHeatMap(heatOn);
  // waiting customer whose pin popup is open: its closest cars (free + with a customer on board) and their lines
  const [popupRideId, setPopupRideId] = useState<number | null>(null);
  const closest = useClosestCars(popupRideId);
  const popupRide = rides.find(r => r.id === popupRideId);
  // waiting customers' pins count up: every second while one waits under a minute, else every 15 s
  const [now, setNow] = useState(() => Date.now());
  const fresh = rides.some(r => r.status === "Ordered" && now - waitingSince(r) < 60_000 && now >= waitingSince(r) - 15_000);
  useEffect(() => {
    const id = window.setInterval(() => setNow(Date.now()), fresh ? 1000 : 15_000);
    return () => window.clearInterval(id);
  }, [fresh]);
  const waitOf = (r: Ride) => (r.status === "Ordered" ? (now - waitingSince(r)) / 1000 : -1);
  // a saved category that no longer exists shows everything
  const activeCategory = categoryId != null && categories.data?.some(c => c.id === categoryId) ? categoryId : null;

  useEffect(() => {
    api<{ tileUrl: string; attribution: string }>("/api/units/map-config", { anonymous: true })
      .then(setTiles)
      .catch(() => setTiles({ tileUrl: "https://tile.openstreetmap.org/{z}/{x}/{y}.png", attribution: t("© OpenStreetMap contributors") }));
  }, []);

  const toggle = (s: UnitStatusName) => {
    const next = new Set(hidden);
    next.has(s) ? next.delete(s) : next.add(s);
    setHidden(next);
    try { localStorage.setItem(HIDDEN_KEY, JSON.stringify([...next])); } catch { /* ignore */ }
  };

  const needle = search.trim().toLowerCase();
  const nearestIds = useMemo(() => new Set(nearest?.map(n => n.feedId)), [nearest]);
  // nearest cars of the ride / order being worked on stay visible whatever the filters say
  const visibleUnits = units.filter(u => nearestIds.has(u.feedId)
    || (!hidden.has(u.statusName) && (activeCategory == null || u.categoryIds?.includes(activeCategory))));
  const pickup = selected?.pickupLat != null ? [selected.pickupLat, selected.pickupLng!] as LatLng : null;
  const destination = selected?.destinationLat != null ? [selected.destinationLat, selected.destinationLng!] as LatLng : null;
  const selectedStops = useMemo(() => (selected?.stops ?? []).filter(s => s.lat != null).map(s => [s.lat!, s.lng!] as LatLng),
    [selected?.stops]);
  const route = useRoute(pickup, destination, selectedStops);

  return (
    <div className={`map-wrap${picking ? " picking" : ""}${routePoints?.length ? " routing" : ""}`}>
      <div className="map-tools">
        <input type="search" placeholder={t("Car number")} value={search} onChange={e => setSearch(e.target.value)} aria-label={t("Find car")} />
        <select className={`map-category${activeCategory != null ? " on" : ""}`} value={activeCategory ?? ""} aria-label={t("Category")}
          onChange={e => pickCategory(e.target.value ? Number(e.target.value) : null)}>
          <option value="">{t("All categories")}</option>
          {[1, 2].map(typeId => {
            const list = (categories.data ?? []).filter(c => c.typeId === typeId).sort((a, b) => a.name.localeCompare(b.name));
            return list.length > 0 && (
              <optgroup key={typeId} label={t(list[0].type)}>
                {list.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
              </optgroup>
            );
          })}
        </select>
        {activeCategory != null && (
          <span className="map-category-count">{t("{n} of {total} cars", { n: visibleUnits.length, total: units.length })}</span>
        )}
        {UNIT_STATUSES.filter(([s]) => s !== "unknown").map(([s, label]) => (
          <label key={s}><input type="checkbox" checked={!hidden.has(s)} onChange={() => toggle(s)} /><i className={`dot ${s}`} />{label}</label>
        ))}
        <button type="button" className={`map-route-btn${routeOpen ? " on" : ""}`} onClick={() => (routeOpen ? closeRoute() : setRouteOpen(true))}>
          {t("Route")}
        </button>
        <button type="button" className={`map-route-btn map-heat-btn${heatOn ? " on" : ""}`} onClick={toggleHeat}
          title={t("Where orders are expected now (same weekday and hour over the last 8 weeks, plus waiting orders), compared with free cars")}>
          🔥 {t("Busy areas")}
          {heatOn && heat.data && (
            <span className="map-heat-legend">
              {HEAT_COLOURS.map(c => <i key={c} style={{ background: c }} />)}
              {t("updated {time}", { time: new Date(heat.data.at).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }) })}
            </span>
          )}
        </button>
      </div>
      {routeOpen && (
        <RoutePanel request={routeRequest} query={routeQuery} points={routePoints} loading={carRoute.isFetching}
          error={carRoute.error ? (carRoute.error as Error).message : null} playhead={playhead} onPlayhead={setPlayhead}
          onShow={qr => { setRouteQuery(qr); setPlayhead(null); }} onClose={closeRoute} />
      )}
      {picking && <div className="pick-hint">{t("Click the map to set the address · Esc to cancel")}</div>}
      <MapContainer center={CENTER} zoom={13} className="map">
        {tiles && <TileLayer url={tiles.tileUrl} attribution={tiles.attribution} maxZoom={19} />}
        <ClickPicker active={picking} onPick={onPick} />
        {heatOn && heat.data && <HeatLayer data={heat.data} />}
        <StandLayer picking={picking} />
        <FitOnce units={units} />
        <FocusRide selected={selected} draft={draft} />
        <FindCar units={units} needle={needle} />

        {visibleUnits.map(u => (
          <Marker key={u.feedId} position={[u.lat, u.lng]} icon={unitIcon(u, needle !== "" && u.title.toLowerCase() === needle)}
            zIndexOffset={nearestIds.has(u.feedId) ? 500 : 0} riseOnHover riseOffset={3000}>
            <Popup minWidth={200}><UnitPopup u={u} onShowRoute={() => showRouteOf(u.title)} /></Popup>
          </Marker>
        ))}

        {/* pre-bookings stay off the map until their "send ahead" time (or while selected) */}
        {rides.filter(r => r.pickupLat != null && r.status !== "PickedUp"
          && (r.id === selected?.id || !isUpcomingPrebooking(r, Date.now()))).map(r => (
          <Marker key={`ride-${r.id}`} position={[r.pickupLat!, r.pickupLng!]} icon={rideIcon(r, r.id === selected?.id, statuses.data, waitOf(r))}
            zIndexOffset={r.id === selected?.id ? 1000 : 200}
            eventHandlers={{
              click: () => onSelectRide(r.id),
              popupopen: () => setPopupRideId(r.id),
              popupclose: () => setPopupRideId(id => (id === r.id ? null : id)),
            }}>
            <Tooltip direction="top" offset={[0, -26]}>#{r.id} {rideWho(r)} · {statusName(statuses.data, r.status, r.assignedAt != null || r.driverId != null)}
              {waitLabel(waitOf(r)) && <> · {t("waiting {time}", { time: waitLabel(waitOf(r))! })}</>}<br />{r.pickupAddress}</Tooltip>
            {/* customers without a car: click = the closest free / busy cars */}
            {r.status === "Ordered" && !picking && (
              <Popup minWidth={280} maxWidth={360}>
                <ClosestCarsPopup ride={r} cars={r.id === popupRideId ? closest.data : undefined} loading={closest.isFetching}
                  error={closest.error ? (closest.error as Error).message : null} onFindCar={title => setSearch(title)}
                  onSent={() => setPopupRideId(null)} />
              </Popup>
            )}
          </Marker>
        ))}

        {selected && destination && <Marker position={destination} icon={flagIcon("B")} />}
        {selected && selectedStops.map((p, i) => <Marker key={`stop-${i}`} position={p} icon={stopIcon(i + 1)} zIndexOffset={900} />)}
        {selected && pickup && destination && (
          <Polyline positions={route.data?.shape ?? [pickup, ...selectedStops, destination]}
            pathOptions={{ color: "#2563eb", weight: 5, opacity: .75, dashArray: route.data?.shape ? undefined : "6 8" }} />
        )}
        {selected && pickup && nearest?.map((n, i) => (
          <Polyline key={n.feedId} positions={[[n.lat, n.lng], pickup]}
            pathOptions={{ color: i === 0 ? "#1f9d55" : "#667085", weight: i === 0 ? 3 : 2, opacity: .8, dashArray: "4 6" }} />
        ))}

        {popupRide?.pickupLat != null && closest.data?.map(c => (
          <Polyline key={`closest-${c.feedId}`}
            positions={c.busy && c.dropOffLat != null
              ? [[c.lat, c.lng], [c.dropOffLat, c.dropOffLng!], [popupRide.pickupLat!, popupRide.pickupLng!]]
              : [[c.lat, c.lng], [popupRide.pickupLat!, popupRide.pickupLng!]]}
            pathOptions={{ color: c.busy ? "#d97706" : "#1f9d55", weight: 3, opacity: .85, dashArray: "4 6" }} />
        ))}
        {popupRide && closest.data?.filter(c => c.busy && c.dropOffLat != null).map(c => (
          <Marker key={`drop-${c.feedId}`} position={[c.dropOffLat!, c.dropOffLng!]} icon={flagIcon("B")} opacity={.7} />
        ))}

        {draft?.pickup && <Marker position={draft.pickup} icon={flagIcon("A")} />}
        {draft?.destination && <Marker position={draft.destination} icon={flagIcon("B")} />}
        {draft?.stops?.map((p, i) => <Marker key={`dstop-${i}`} position={p} icon={stopIcon(i + 1)} />)}
        {/* the order's route is shown on the map inside the order form, not here */}
        {routePoints && <RouteLayer points={routePoints} playhead={playhead} />}
      </MapContainer>
    </div>
  );
}

function UnitPopup({ u, onShowRoute }: { u: Unit; onShowRoute: () => void }) {
  const statuses = useRideStatuses();
  const label = UNIT_STATUSES.find(s => s[0] === u.statusName)?.[1] ?? u.statusName;
  return (
    <div className="popup">
      <h3>{u.title} <span className={`badge ${u.statusName}`}>{label}</span>{u.fromApp && <span className="badge app" title={t("Position from the driver app")}>{t("Driver app")}</span>}</h3>
      {u.vehicle ? <p><b>{u.vehicle.registration}</b> · {u.vehicle.make} {u.vehicle.model}{u.vehicle.color ? ` · ${u.vehicle.color}` : ""}</p>
        : <p className="muted">{t("No active vehicle with number {title}", { title: u.title })}</p>}
      {u.drivers.map(d => (
        <p key={d.id}>{d.name}{d.driverNumber ? ` (${d.driverNumber})` : ""}{d.phone ? ` · ${d.phone}` : ""}{" "}
          <button type="button" className="small" onClick={() => openMessages({ driverId: d.id, rideId: u.ride?.id })}
            title={t("Send a message to {driver}", { driver: d.name })}>✉</button></p>
      ))}
      {u.shift && <ShiftLine shift={u.shift} car={u.title} />}
      {u.ride && <p>{t("Ride #{id}", { id: u.ride.id })} ({statusName(statuses.data, u.ride.status, true)}){u.ride.passengerName ? `, ${u.ride.passengerName}` : ""}<br />
        {u.ride.pickupAddress}{u.ride.destinationAddress ? ` → ${u.ride.destinationAddress}` : ""}</p>}
      <button type="button" className="small" onClick={onShowRoute}>{t("Show route")}</button>
    </div>
  );
}

/** Driver logged in to the car (driver app) + the dispatcher's "End shift" (asks first). */
function ShiftLine({ shift, car }: { shift: NonNullable<Unit["shift"]>; car: string }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [busy, setBusy] = useState(false);
  async function end() {
    if (!window.confirm(t("End the shift of {driver} in car {car}?", { driver: shift.driver, car }))) return;
    setBusy(true);
    try {
      await api(`/api/shifts/${shift.id}/end`, { method: "POST" });
      toast(t("Shift ended"), "success");
      qc.invalidateQueries({ queryKey: ["units"] });
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), "error");
    } finally {
      setBusy(false);
    }
  }
  return (
    <p className="shift-line">
      {t("On shift: {driver} since {time}", { driver: shift.driver, time: time(shift.startedAt) })}
      {shift.pauseStartedAt && <span className="chip warn">{t("on pause since {time}", { time: time(shift.pauseStartedAt) })}</span>}
      {" "}<button type="button" className="small danger" disabled={busy} onClick={() => void end()}>{t("End shift")}</button>
    </p>
  );
}

function ClickPicker({ active, onPick }: { active: boolean; onPick: (p: LatLng) => void }) {
  useMapEvents({ click: e => { if (active) onPick([e.latlng.lat, e.latlng.lng]); } });
  return null;
}

/** First time cars arrive: show them all. */
function FitOnce({ units }: { units: Unit[] }) {
  const map = useMap();
  const done = useRef(false);
  useEffect(() => {
    if (done.current || units.length === 0) return;
    done.current = true;
    map.fitBounds(L.latLngBounds(units.map(u => [u.lat, u.lng])), { padding: [40, 40], maxZoom: 14 });
  }, [units, map]);
  return null;
}

/** Selecting a ride (or entering addresses) moves the map to it, once per change. */
function FocusRide({ selected, draft }: { selected: Ride | undefined; draft: Draft | null }) {
  const map = useMap();
  const points: LatLng[] = [];
  if (selected?.pickupLat != null) points.push([selected.pickupLat, selected.pickupLng!]);
  if (selected?.destinationLat != null) points.push([selected.destinationLat, selected.destinationLng!]);
  for (const s of selected?.stops ?? []) if (s.lat != null) points.push([s.lat, s.lng!]);
  if (draft?.pickup) points.push(draft.pickup);
  if (draft?.destination) points.push(draft.destination);
  for (const p of draft?.stops ?? []) points.push(p);
  const key = `${selected?.id ?? ""}|${points.map(p => p.join(",")).join(";")}`;
  useEffect(() => {
    if (points.length === 1) map.setView(points[0], Math.max(map.getZoom(), 15));
    else if (points.length > 1) map.fitBounds(L.latLngBounds(points), { padding: [60, 60], maxZoom: 16 });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, map]);
  return null;
}

function FindCar({ units, needle }: { units: Unit[]; needle: string }) {
  const map = useMap();
  useEffect(() => {
    const hit = needle && units.find(u => u.title.toLowerCase() === needle);
    if (hit) map.setView([hit.lat, hit.lng], Math.max(map.getZoom(), 15));
    // only when the search text changes, not on every position update
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [needle, map]);
  return null;
}

// ---- icons (cached: markers are re-rendered every 5 s) ----

const iconCache = new Map<string, L.DivIcon>();
function cached(key: string, make: () => L.DivIcon) {
  let icon = iconCache.get(key);
  if (!icon) { icon = make(); iconCache.set(key, icon); }
  return icon;
}

const esc = (s: string) => s.replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]!));

export function unitIcon(u: Unit, hit: boolean) {
  const heading = Math.round(u.heading / 5) * 5;
  return cached(`u|${u.statusName}|${heading}|${u.title}|${!!u.vehicle}|${hit}`, () => L.divIcon({
    className: "",
    iconSize: [34, 34], iconAnchor: [17, 17], popupAnchor: [0, -14],
    html: `<div class="unit ${u.statusName}${u.vehicle ? "" : " nomatch"}${hit ? " hit" : ""}">
      <svg viewBox="0 0 34 34" style="transform: rotate(${heading}deg)">
        <circle cx="17" cy="17" r="9" stroke="#fff" stroke-width="2"/>
        <path d="M17 2 L22 10 L12 10 Z" stroke="#fff" stroke-width="1"/>
      </svg><span>${esc(u.title)}</span></div>`,
  }));
}

/** Ride pin in its ride_statuses colour (dark number on light colours). */
function rideIcon(r: Ride, selected: boolean, rows: RideStatusRow[] | undefined, waitSeconds: number) {
  // waiting customer (user's choice): the waiting time inside the pin, coloured green / amber / red by it
  const wait = waitLabel(waitSeconds);
  if (wait) {
    const level = waitLevel(waitSeconds);
    return cached(`w|${r.id}|${wait}|${level}|${selected}`, () => L.divIcon({
      className: "",
      iconSize: [28, 36], iconAnchor: [14, 34],
      html: `<div class="ride-pin wait wait-${level}${selected ? " selected" : ""}"><span>${wait}</span></div>`,
    }));
  }
  const hex = rows?.find(s => s.id === rideStatusId(r.status, r.assignedAt != null || r.driverId != null))?.color;
  const c = statusColors(hex);
  return cached(`r|${r.id}|${r.status}|${selected}|${hex ?? ""}`, () => L.divIcon({
    className: "",
    iconSize: [28, 36], iconAnchor: [14, 34],
    html: `<div class="ride-pin ${r.status}${selected ? " selected" : ""}"${hex ? ` style="background:${c.background}"` : ""}><span${hex ? ` style="color:${c.color}"` : ""}>${r.id}</span></div>`,
  }));
}

function flagIcon(letter: "A" | "B") {
  return cached(`f|${letter}`, () => L.divIcon({
    className: "", iconSize: [26, 26], iconAnchor: [13, 13],
    html: `<div class="flag ${letter}">${letter}</div>`,
  }));
}

/** Numbered marker of an extra stop (1 = first after the pickup). Shared with the order form map. */
export function stopIcon(n: number) {
  return cached(`s|${n}`, () => L.divIcon({
    className: "", iconSize: [22, 22], iconAnchor: [11, 11],
    html: `<div class="flag stop">${n}</div>`,
  }));
}

function loadHidden(): UnitStatusName[] {
  try { return JSON.parse(localStorage.getItem(HIDDEN_KEY) ?? '["offline"]'); } catch { return ["offline"]; }
}

import { useEffect, useRef } from "react";
import { MapContainer, Marker, Popup, TileLayer, useMap } from "react-leaflet";
import L from "leaflet";
import { useMapConfig } from "../api/hooks";
import { MapStart, useStartCenter } from "../components/MapStart";
import type { Unit } from "../api/types";
import { unitIcon } from "../components/DispatchMap";
import { UNIT_STATUSES } from "../format";
import { t } from "../i18n";
import { usePartnerDrivers, usePartnerUnits, usePartnerVehicles } from "./api";

/** The company's cars from the live feed (refreshed every 5 s). */
export function PartnerMap({ canSeeRides }: { canSeeRides: boolean }) {
  const tiles = useMapConfig().data;
  const startCenter = useStartCenter();
  const units = usePartnerUnits(true);
  const list = units.data?.units ?? [];
  const label = (u: Unit) => UNIT_STATUSES.find(([k]) => k === u.statusName)?.[1] ?? u.statusName;
  return (
    <div className="partner-map">
      <div className="partner-map-bar">
        <strong>{t("{n} cars", { n: list.length })}</strong>
        {units.data && !units.data.feedOk && <span className="error small">{t("Car positions are not up to date")}</span>}
        {units.error && <span className="error small">{(units.error as Error).message}</span>}
      </div>
      <MapContainer center={startCenter} zoom={12} className="map">
        <MapStart />
        {tiles && <TileLayer url={tiles.tileUrl} attribution={tiles.attribution} maxZoom={19} />}
        <FitOnce units={list} />
        {list.map(u => (
          <Marker key={u.feedId} position={[u.lat, u.lng]} icon={unitIcon(u, false)}>
            <Popup>
              <strong>{u.title}</strong> · {label(u)}
              {u.vehicle && <div>{u.vehicle.registration} · {u.vehicle.make} {u.vehicle.model}</div>}
              {u.drivers.map(d => <div key={d.id}>{d.name}{d.phone ? ` · ${d.phone}` : ""}</div>)}
              {canSeeRides && u.ride && <div className="muted">{u.ride.pickupAddress}{u.ride.destinationAddress ? ` → ${u.ride.destinationAddress}` : ""}</div>}
            </Popup>
          </Marker>
        ))}
      </MapContainer>
    </div>
  );
}

/** Zooms to the company's cars the first time they arrive. */
function FitOnce({ units }: { units: Unit[] }) {
  const map = useMap();
  const done = useRef(false);
  // the flex layout sizes the map after Leaflet measured it: measure again, and on every resize
  useEffect(() => {
    const fix = () => map.invalidateSize();
    const timer = setTimeout(fix, 0);
    const observer = new ResizeObserver(fix);
    observer.observe(map.getContainer());
    return () => { clearTimeout(timer); observer.disconnect(); };
  }, [map]);
  useEffect(() => {
    if (done.current || units.length === 0) return;
    done.current = true;
    map.fitBounds(L.latLngBounds(units.map(u => [u.lat, u.lng] as [number, number])), { padding: [40, 40], maxZoom: 14, animate: false });
  }, [units, map]);
  return null;
}

export function PartnerDrivers() {
  const drivers = usePartnerDrivers(true);
  return (
    <div className="dash-card">
      <div className="dash-card-head"><h2>{t("Drivers")}</h2></div>
      {drivers.error && <p className="error">{(drivers.error as Error).message}</p>}
      {drivers.data?.length === 0 && <p className="muted">{t("No drivers.")}</p>}
      {!!drivers.data?.length && (
        <div className="table-scroll">
          <table className="grid">
            <thead><tr><th>{t("Name")}</th><th>{t("Unit no.")}</th><th>{t("Phone")}</th><th>{t("Email")}</th><th>{t("Default vehicle")}</th><th>{t("Status")}</th></tr></thead>
            <tbody>
              {drivers.data.map(d => (
                <tr key={d.id} className={d.active ? "" : "dim"}>
                  <td>{d.surname} {d.name}</td>
                  <td>{d.driverNumber ?? "–"}</td>
                  <td className="nowrap">{d.phone}</td>
                  <td>{d.email ?? "–"}</td>
                  <td>{d.defaultVehicle ? `${d.defaultVehicle}${d.defaultVehicleNumber ? ` (${d.defaultVehicleNumber})` : ""}` : "–"}</td>
                  <td>{!d.active ? t("inactive") : d.blocked ? t("blocked") : t("active")}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

export function PartnerVehicles() {
  const vehicles = usePartnerVehicles(true);
  return (
    <div className="dash-card">
      <div className="dash-card-head"><h2>{t("Vehicles")}</h2></div>
      {vehicles.error && <p className="error">{(vehicles.error as Error).message}</p>}
      {vehicles.data?.length === 0 && <p className="muted">{t("No vehicles.")}</p>}
      {!!vehicles.data?.length && (
        <div className="table-scroll">
          <table className="grid">
            <thead><tr><th>{t("Car no.")}</th><th>{t("Registration")}</th><th>{t("Make")}</th><th>{t("Model")}</th><th>{t("Year")}</th><th className="num">{t("Seats")}</th><th>{t("Status")}</th></tr></thead>
            <tbody>
              {[...vehicles.data].sort((a, b) => (a.vehicleNumber ?? "").localeCompare(b.vehicleNumber ?? "", undefined, { numeric: true })).map(v => (
                <tr key={v.id} className={v.active ? "" : "dim"}>
                  <td>{v.vehicleNumber ?? "–"}</td>
                  <td className="nowrap">{v.registration}</td>
                  <td>{v.make}</td>
                  <td>{v.model}</td>
                  <td>{v.year ?? "–"}</td>
                  <td className="num">{v.seats}</td>
                  <td>{!v.active ? t("inactive") : v.blocked ? t("blocked") : t("active")}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

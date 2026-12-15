import { useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useMap } from "react-leaflet";
import { refreshAll, rideApi } from "../api/hooks";
import { useToast } from "./Toast";
import { api } from "../api/client";
import type { Category, Ride, UnitDriver, UnitVehicle } from "../api/types";
import { docLabel, rideWho } from "../format";
import { t } from "../i18n";
import { StatusBadge } from "./StatusBadge";

/** A car in the map's closest-cars popup: free, or busy = customer on board, driving via dropOff* to this customer. */
export interface ClosestCar {
  feedId: number;
  title: string;
  lat: number;
  lng: number;
  vehicle: UnitVehicle;
  driver: UnitDriver | null;
  busy: boolean;
  distanceKm: number;
  etaMin: number | null;
  byRoad: boolean;
  dropOffAddress: string | null;
  dropOffLat: number | null;
  dropOffLng: number | null;
  dropOffKm: number | null;
  dropOffMin: number | null;
  missingSpecialRequests: Category[];
}

/** The 3 closest cars (free + with a customer on board) for a waiting ride, while its map popup is open. */
export const useClosestCars = (rideId: number | null) =>
  useQuery({
    queryKey: ["nearest", "closest", rideId],
    queryFn: () => api<ClosestCar[]>(`/api/rides/${rideId}/closest-cars?limit=3`),
    enabled: rideId != null,
    refetchInterval: 10000,
  });

const kmMin = (km: number, min: number | null) =>
  `${km.toLocaleString(undefined, { maximumFractionDigits: 1 })} km${min != null ? ` · ${min} min` : ""}`;

/** Popup of a waiting customer's pin on the dispatcher map: who / where, then the closest cars by road km. */
export function ClosestCarsPopup({ ride, cars, loading, error, onFindCar, onSent }: {
  ride: Ride; cars: ClosestCar[] | undefined; loading: boolean; error: string | null; onFindCar: (title: string) => void;
  onSent: () => void;
}) {
  const map = useMap();
  const qc = useQueryClient();
  const toast = useToast();
  const [sending, setSending] = useState<number | null>(null);
  // same assign as the call center: the ride is offered to the car's driver (driver app offer / radio "Driver confirmed")
  async function send(c: ClosestCar) {
    if (!c.driver || sending != null) return;
    setSending(c.feedId);
    try {
      const res = await rideApi.assign(ride.id, c.driver.id, c.vehicle.id);
      toast(t("Ride #{id} offered to {driver} · press Driver confirmed when they accept", { id: ride.id, driver: `${c.title} · ${c.driver.name}` }), "success");
      if (res.missingSpecialRequests.length)
        toast(t("Missing special requests: {requests}", { requests: res.missingSpecialRequests.map(x => x.name).join(", ") }), "warning");
      if (res.expiredDocuments.length)
        toast(t("Expired documents: {documents}", { documents: res.expiredDocuments.map(d => `${d.ownerName} ${docLabel(d.documentType)}`).join(", ") }), "warning");
      map.closePopup();
      onSent();
    } catch (e) {
      toast((e as Error).message, "error");
    } finally {
      setSending(null);
      refreshAll(qc);
    }
  }
  return (
    <div className="popup closest-cars">
      <h3>#{ride.id} {rideWho(ride)} <StatusBadge status={ride.status} hadDriver={ride.assignedAt != null || ride.driverId != null} /></h3>
      <p>{ride.pickupAddress}</p>
      <h4>{t("Closest cars")}</h4>
      {error ? <p className="error">{error}</p>
        : !cars ? <p className="muted">{loading ? t("Loading…") : ""}</p>
        : cars.length === 0 ? <p className="muted">{t("No free or busy cars nearby")}</p>
        : (
          <ol>
            {cars.map(c => (
              <li key={c.feedId}>
                <div className="closest-main">
                <button type="button" className="link" onClick={() => onFindCar(c.title)} title={t("Show on the map")}>
                  <b>{c.title}</b>
                </button>
                {" "}{c.driver?.name ?? <span className="muted">{t("No driver")}</span>}
                <span className="closest-km">{kmMin(c.distanceKm, c.etaMin)}{!c.byRoad && <span className="muted"> ({t("straight line")})</span>}</span>
                <div>
                  {c.busy
                    ? <span className="chip busy">{t("With customer")}</span>
                    : <span className="chip free">{t("Free")}</span>}
                  {c.busy && c.dropOffAddress && (
                    <span className="muted closest-drop">
                      {t("drops off at {address} ({distance}), then to the customer",
                        { address: c.dropOffAddress, distance: kmMin(c.dropOffKm ?? 0, c.dropOffMin) })}
                    </span>
                  )}
                </div>
                {c.missingSpecialRequests.length > 0 && (
                  <div className="closest-missing">{t("Missing: {requests}", { requests: c.missingSpecialRequests.map(m => m.name).join(", ") })}</div>
                )}
                </div>
                {c.driver && (
                  <button type="button" className="small primary closest-send" disabled={sending != null} onClick={() => send(c)}
                    title={t("Send the ride to car {car}", { car: c.title })}>
                    {sending === c.feedId ? t("Sending…") : t("Send")}
                  </button>
                )}
              </li>
            ))}
          </ol>
        )}
    </div>
  );
}

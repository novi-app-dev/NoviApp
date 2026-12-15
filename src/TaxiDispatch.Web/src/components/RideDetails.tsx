import { useState, type FormEvent, type ReactNode } from "react";
import type { UseQueryResult } from "@tanstack/react-query";
import { useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import { refreshAll, rideApi, useDriverSearch, useRideAction } from "../api/hooks";
import type { NearestUnit, Ride } from "../api/types";
import { useRideSuggestion } from "../api/hooks";
import { useDebounced } from "./AddressInput";
import { dateTime, docLabel, sourceLabel, isUpcomingPrebooking, money, prebookAlertMinutes, time, suggestionReason } from "../format";
import { hasRidePrice, RidePrice } from "./RidePrice";
import { paymentFacts } from "./RidePayment";
import { useToast } from "./Toast";
import { AuditHistory } from "./AuditHistory";
import { openMessages } from "./Messages";
import { StatusBadge } from "./StatusBadge";
import { declinedText } from "./OfferAlerts";
import { can } from "../admin/useCrud";

import { t } from "../i18n";
interface Props {
  ride: Ride;
  nearest: UseQueryResult<NearestUnit[]>;
  onEdit: () => void;
  onClose: () => void;
}

type Dialog = "none" | "cancel" | "complete";

export function RideDetails({ ride: r, nearest, onEdit, onClose }: Props) {
  const action = useRideAction();
  const [dialog, setDialog] = useState<Dialog>("none");
  const run = (path: string, body?: unknown) => action.mutate({ path: `/api/rides/${r.id}/${path}`, body });
  const canAssign = r.status === "Ordered" || r.status === "Assigning" || r.status === "Assigned";
  const hasCar = r.status === "Assigning" || r.status === "Assigned";
  // every open ride can be changed (also with passenger, e.g. a new destination); cancel only before pickup
  const isOpen = canAssign || r.status === "PickedUp";
  // pre-booking before its "send ahead" time: edit / cancel / assign ahead; pickup, no-show and nearest cars come later
  const upcoming = isUpcomingPrebooking(r, Date.now());

  return (
    <div className="panel">
      <div className="panel-head">
        <h2>{t("Ride #{id}", { id: r.id })} <StatusBadge status={r.status} hadDriver={r.assignedAt != null || r.driverId != null} />
          {upcoming && <span className="status prebook">{t("Pre-booked")}</span>}</h2>
        <button className="icon" onClick={onClose} aria-label={t("Close")}>×</button>
      </div>

      <dl className="facts">
        <Fact label={t("Passenger")}>{r.passengerName ?? r.client ?? "–"}{r.passengers > 1 ? ` (${r.passengers})` : ""}</Fact>
        {r.company && <Fact label={t("Company")}>{r.company}</Fact>}
        {r.mobileUser && <Fact label={t("App user")}>{r.mobileUser}</Fact>}
        {r.passengerPhone && <Fact label={t("Phone")}><a href={`tel:${r.passengerPhone}`}>{r.passengerPhone}</a></Fact>}
        <Fact label={t("Pickup")}>{r.pickupAddress}{r.pickupLat == null && <span className="warn">{" "}{t("(location unknown)")}</span>}</Fact>
        <Fact label={t("Source")}>{sourceLabel(r.source)}</Fact>
        <Fact label={t("Zone")}>{r.zone ?? <span className="muted">{t("outside all zones")}</span>}{r.stand && <span className="muted"> · {t("stand {stand}", { stand: r.stand })}</span>}</Fact>
        {r.stops?.length > 0 && (
          <Fact label={t("Stops on the way")}>
            <ol className="stop-list">{r.stops.map((s, i) => (
              <li key={i}>{s.address}{s.lat == null && <span className="warn">{" "}{t("(location unknown)")}</span>}</li>
            ))}</ol>
          </Fact>
        )}
        {r.destinationAddress && <Fact label={t("Destination")}>{r.destinationAddress}</Fact>}
        {r.arrivedAt && <Fact label={t("At pickup")}>{time(r.arrivedAt)} <span className="muted">· {t("driver app")}</span></Fact>}
        <Fact label={t("When")}>{r.pickupAt ? dateTime(r.pickupAt) : t("As soon as possible")} <span className="muted">· {t("ordered {time}", { time: time(r.createdAt) })}</span></Fact>
        {r.routeDistanceKm != null && <Fact label={t("Route")}>{t("{km} km · {min} min", { km: r.routeDistanceKm, min: r.routeDurationMin })}</Fact>}
        <Fact label={hasRidePrice(r.status) ? t("Ride price") : t("Info price")}><RidePrice status={r.status} finalPrice={r.finalPrice} estimatedPriceMin={r.estimatedPriceMin} estimatedPriceMax={r.estimatedPriceMax} /> <span className="muted">· {r.tariff}{r.discountPercent ? `, −${r.discountPercent}%` : ""}</span></Fact>
        {hasRidePrice(r.status) && paymentFacts(r, can("supervisor")).filter(([k]) => k !== t("Paid"))
          .map(([k, v]) => <Fact key={k} label={k}>{v}</Fact>)}
        {r.paymentType && <Fact label={t("Payment")}>{r.paymentType}{r.signatureRequired ? ` · ${t("signature")}` : ""}</Fact>}
        {r.driver && <Fact label={t("Car")}>{r.vehicle ?? t("no car")} · {r.driver}{r.driverNumber ? ` (${r.driverNumber})` : ""}
          {r.driverId != null && <>{" "}<button type="button" className="small" onClick={() => openMessages({ driverId: r.driverId!, rideId: r.id })}
            title={t("Send a message to the driver about this ride")}>✉ {t("Message")}</button></>}</Fact>}
        {r.status === "Ordered" && r.declinedOffer && <Fact label={t("Last offer")}><span className="chip declined">{declinedText(r.declinedOffer)}</span> <span className="muted">· {time(r.declinedOffer.answeredAt)}</span></Fact>}
        {r.specialRequests.length > 0 && <Fact label={t("Requests")}>{r.specialRequests.map(c => <span key={c.id} className="chip">{c.name}</span>)}</Fact>}
        {r.note && <Fact label={t("Note")}>{r.note}</Fact>}
      </dl>

      <div className="actions wrap">
        {r.status === "Assigning" && <button className="primary" disabled={action.isPending} onClick={() => run("confirm")}
          title={t("The driver accepted the ride")}>{t("Driver confirmed")}</button>}
        {hasCar && !upcoming && <button className={r.status === "Assigned" ? "primary" : ""} disabled={action.isPending} onClick={() => run("pickup")}>{t("Picked up")}</button>}
        {r.status === "PickedUp" && <button className="primary" onClick={() => setDialog("complete")}>{t("Complete…")}</button>}
        {isOpen && <button className={upcoming ? "primary" : ""} onClick={onEdit}>{t("Edit")}</button>}
        {hasCar && <button disabled={action.isPending} onClick={() => run("assign", { driverId: null })}>{t("Unassign")}</button>}
        {hasCar && !upcoming && <button disabled={action.isPending} onClick={() => run("no-show")}>{t("No-show")}</button>}
        {canAssign && <button className="danger" onClick={() => setDialog("cancel")}>{t("Cancel ride…")}</button>}
      </div>

      {dialog === "cancel" && <CancelForm onCancel={() => setDialog("none")} onSubmit={reason => { run("cancel", { reason }); setDialog("none"); }} />}
      {dialog === "complete" && <CompleteForm ride={r} onCancel={() => setDialog("none")} onDone={onClose} />}

      {canAssign && !upcoming && <NearestList ride={r} nearest={nearest} />}
      {upcoming && <p className="muted small">{t("Nearest free cars show from {n} minutes before pickup. You can assign a driver ahead below.", { n: prebookAlertMinutes(r) })}</p>}
      {canAssign && <DriverAssign ride={r} />}
      {can("supervisor") && <AuditHistory entity="rides" id={r.id} />}
    </div>
  );
}

function Fact({ label, children }: { label: string; children: ReactNode }) {
  return <><dt>{label}</dt><dd>{children}</dd></>;
}

function useAssign(ride: Ride) {
  const qc = useQueryClient();
  const toast = useToast();
  const [busy, setBusy] = useState<number | null>(null);
  async function assign(driverId: number, vehicleId: number | null, label: string) {
    setBusy(driverId);
    try {
      const res = await rideApi.assign(ride.id, driverId, vehicleId);
      toast(t("Ride #{id} offered to {driver} · press Driver confirmed when they accept", { id: ride.id, driver: label }), "success");
      if (res.missingSpecialRequests.length)
        toast(t("Missing special requests: {requests}", { requests: res.missingSpecialRequests.map(c => c.name).join(", ") }), "warning");
      if (res.expiredDocuments.length)
        toast(t("Expired documents: {documents}", { documents: res.expiredDocuments.map(d => `${d.ownerName} ${docLabel(d.documentType)}`).join(", ") }), "warning");
    } catch (e) {
      toast((e as Error).message, "error");
    } finally {
      setBusy(null);
      refreshAll(qc);
    }
  }
  return { assign, busy };
}

function NearestList({ ride, nearest }: { ride: Ride; nearest: UseQueryResult<NearestUnit[]> }) {
  const { assign, busy } = useAssign(ride);
  const suggestion = useRideSuggestion(ride);
  if (ride.pickupLat == null) return <p className="muted small">{t("Nearest cars need the pickup location.")}</p>;
  const suggested = suggestion.data?.car ?? null;
  // the suggested car first, then the nearest ones
  const list = suggested ? [suggested, ...(nearest.data ?? []).filter(n => n.feedId !== suggested.feedId)] : nearest.data ?? [];
  return (
    <section className="nearest">
      <h3>{t("Nearest free cars")}</h3>
      {suggestion.data && (
        <p className={`suggest-line small${suggested ? "" : " warn"}`}>
          {suggested ? <>★ {t("Suggested:")} <b>{suggested.title}</b> · {suggestionReason(suggestion.data)}</> : suggestionReason(suggestion.data)}
        </p>
      )}
      {nearest.isLoading && <p className="muted small">{t("Searching…")}</p>}
      {nearest.error && <p className="error small">{nearest.error.message}</p>}
      {nearest.data && list.length === 0 && <p className="muted small">{t("No free car with a known vehicle right now.")}</p>}
      <ol>
        {list.map(n => (
          <li key={n.feedId} className={`${n.vehicle.id === ride.vehicleId ? "current" : ""}${n.feedId === suggested?.feedId ? " suggested" : ""}`}>
            <div className="eta">{n.etaMin != null ? <b>{t("{n} min", { n: n.etaMin })}</b> : "–"}<span>{n.byRoad ? t("{km} km", { km: n.distanceKm }) : t("{km} km air", { km: n.distanceKm })}</span></div>
            <div className="who">
              <b>{n.feedId === suggested?.feedId ? "★ " : ""}{n.title}</b> · {n.vehicle.registration} <span className="muted">{n.vehicle.make} {n.vehicle.model}</span>
              <div className="small">{n.driver ? n.driver.name : <span className="warn">{t("No driver set for this car")}</span>}</div>
              {n.missingSpecialRequests.length > 0 && <div className="small warn">{t("Missing: {requests}", { requests: n.missingSpecialRequests.map(c => c.name).join(", ") })}</div>}
            </div>
            <button className="primary" disabled={!n.driver || busy != null || n.vehicle.id === ride.vehicleId}
              onClick={() => n.driver && assign(n.driver.id, n.vehicle.id, `${n.title} (${n.driver.name})`)}>
              {n.vehicle.id === ride.vehicleId ? t("Assigned") : busy === n.driver?.id ? "…" : t("Assign")}
            </button>
          </li>
        ))}
      </ol>
    </section>
  );
}

/** Assign any active driver by name / number / phone (cars without position, or a different car). */
function DriverAssign({ ride }: { ride: Ride }) {
  const [text, setText] = useState("");
  const search = useDriverSearch(useDebounced(text, 300));
  const { assign, busy } = useAssign(ride);
  const drivers = (search.data?.items ?? []).filter(d => d.active);
  return (
    <section className="driver-assign">
      <h3>{t("Assign a driver")}</h3>
      <input type="search" placeholder={t("Name, number or phone")} value={text} onChange={e => setText(e.target.value)} aria-label={t("Find driver")} />
      {text.trim().length >= 2 && search.data && drivers.length === 0 && <p className="muted small">{t("No driver found.")}</p>}
      <ul>
        {drivers.map(d => (
          <li key={d.id}>
            <span>{d.name} {d.surname}{d.driverNumber ? ` (${d.driverNumber})` : ""} <span className="muted small">{d.defaultVehicle ?? t("no default car")}</span></span>
            {d.blocked ? <span className="warn small">{t("blocked")}</span>
              : <button disabled={busy != null || d.id === ride.driverId} onClick={() => { assign(d.id, null, `${d.name} ${d.surname}`); setText(""); }}>
                  {d.id === ride.driverId ? t("Assigned") : t("Assign")}
                </button>}
          </li>
        ))}
      </ul>
    </section>
  );
}

function CancelForm({ onCancel, onSubmit }: { onCancel: () => void; onSubmit: (reason: string | null) => void }) {
  const [reason, setReason] = useState("");
  return (
    <form className="dialog" onSubmit={e => { e.preventDefault(); onSubmit(reason.trim() || null); }}>
      <label>{t("Reason")}<input value={reason} onChange={e => setReason(e.target.value)} maxLength={300} autoFocus placeholder={t("e.g. client called back")} /></label>
      <div className="actions">
        <button className="danger">{t("Cancel the ride")}</button>
        <button type="button" onClick={onCancel}>{t("Back")}</button>
      </div>
    </form>
  );
}

function CompleteForm({ ride, onCancel, onDone }: { ride: Ride; onCancel: () => void; onDone: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [km, setKm] = useState("");
  const [wait, setWait] = useState("");
  const [price, setPrice] = useState("");
  const [busy, setBusy] = useState(false);
  const num = (s: string) => (s.trim() === "" ? null : Number(s.replace(",", ".")));

  async function submit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    try {
      const done = await api<Ride>(`/api/rides/${ride.id}/complete`, {
        method: "POST", body: { finalDistanceKm: num(km), waitMinutes: num(wait), finalPrice: num(price) },
      });
      toast(done.finalPrice != null ? t("Ride #{id} completed: {price}", { id: ride.id, price: money(done.finalPrice) }) : t("Ride #{id} completed", { id: ride.id }), "success");
      refreshAll(qc);
      onDone();
    } catch (err) {
      toast((err as Error).message, "error");
      refreshAll(qc);
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="dialog" onSubmit={submit}>
      <p className="muted small">{t("Leave empty to use the route km and the tariff price.")}</p>
      <div className="row">
        <label>{t("Km")}<input inputMode="decimal" value={km} onChange={e => setKm(e.target.value)} placeholder={ride.routeDistanceKm?.toString() ?? ""} autoFocus /></label>
        <label>{t("Waiting min")}<input inputMode="numeric" value={wait} onChange={e => setWait(e.target.value)} placeholder="0" /></label>
        <label>{t("Price €")}<input inputMode="decimal" value={price} onChange={e => setPrice(e.target.value)} placeholder={t("tariff")} /></label>
      </div>
      <div className="actions">
        <button className="primary" disabled={busy}>{busy ? "…" : t("Complete ride")}</button>
        <button type="button" onClick={onCancel}>{t("Back")}</button>
      </div>
    </form>
  );
}

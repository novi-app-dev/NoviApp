import { useState, type FormEvent, type ReactNode } from "react";
import type { UseQueryResult } from "@tanstack/react-query";
import { useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import { refreshAll, rideApi, useDriverSearch, useRideAction } from "../api/hooks";
import type { NearestUnit, Ride } from "../api/types";
import { useRideSuggestion } from "../api/hooks";
import { useDebounced } from "./AddressInput";
import { dateTime, docLabel, isUpcomingPrebooking, money, PREBOOK_LEAD_MIN, priceRange, RIDE_STATUS_LABEL, time, suggestionReason } from "../format";
import { useToast } from "./Toast";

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
  const canAssign = r.status === "Ordered" || r.status === "Assigned";
  // every open ride can be changed (also with passenger, e.g. a new destination); cancel only before pickup
  const isOpen = canAssign || r.status === "PickedUp";
  // pre-booking more than 30 min ahead: edit / cancel / assign ahead; pickup, no-show and nearest cars come later
  const upcoming = isUpcomingPrebooking(r, Date.now());

  return (
    <div className="panel">
      <div className="panel-head">
        <h2>Ride #{r.id} <span className={`status ${r.status}`}>{RIDE_STATUS_LABEL[r.status]}</span>
          {upcoming && <span className="status prebook">Pre-booked</span>}</h2>
        <button className="icon" onClick={onClose} aria-label="Close">×</button>
      </div>

      <dl className="facts">
        <Fact label="Passenger">{r.passengerName ?? r.client ?? "–"}{r.passengers > 1 ? ` (${r.passengers})` : ""}</Fact>
        {r.company && <Fact label="Company">{r.company}</Fact>}
        {r.passengerPhone && <Fact label="Phone"><a href={`tel:${r.passengerPhone}`}>{r.passengerPhone}</a></Fact>}
        <Fact label="Pickup">{r.pickupAddress}{r.pickupLat == null && <span className="warn"> (location unknown)</span>}</Fact>
        <Fact label="Zone">{r.zone ?? <span className="muted">outside all zones</span>}{r.stand && <span className="muted"> · stand {r.stand}</span>}</Fact>
        {r.destinationAddress && <Fact label="Destination">{r.destinationAddress}</Fact>}
        <Fact label="When">{r.pickupAt ? dateTime(r.pickupAt) : "As soon as possible"} <span className="muted">· ordered {time(r.createdAt)}</span></Fact>
        {r.routeDistanceKm != null && <Fact label="Route">{r.routeDistanceKm} km · {r.routeDurationMin} min</Fact>}
        <Fact label="Price">{priceRange(r.estimatedPriceMin, r.estimatedPriceMax) ?? "–"} <span className="muted">· {r.tariff}{r.discountPercent ? `, −${r.discountPercent}%` : ""}</span></Fact>
        {r.paymentType && <Fact label="Payment">{r.paymentType}{r.signatureRequired ? " · signature" : ""}</Fact>}
        {r.driver && <Fact label="Car">{r.vehicle ?? "no car"} · {r.driver}{r.driverNumber ? ` (${r.driverNumber})` : ""}</Fact>}
        {r.specialRequests.length > 0 && <Fact label="Requests">{r.specialRequests.map(c => <span key={c.id} className="chip">{c.name}</span>)}</Fact>}
        {r.note && <Fact label="Note">{r.note}</Fact>}
      </dl>

      <div className="actions wrap">
        {r.status === "Assigned" && !upcoming && <button className="primary" disabled={action.isPending} onClick={() => run("pickup")}>Picked up</button>}
        {r.status === "PickedUp" && <button className="primary" onClick={() => setDialog("complete")}>Complete…</button>}
        {isOpen && <button className={upcoming ? "primary" : ""} onClick={onEdit}>Edit</button>}
        {r.status === "Assigned" && <button disabled={action.isPending} onClick={() => run("assign", { driverId: null })}>Unassign</button>}
        {r.status === "Assigned" && !upcoming && <button disabled={action.isPending} onClick={() => run("no-show")}>No-show</button>}
        {canAssign && <button className="danger" onClick={() => setDialog("cancel")}>Cancel ride…</button>}
      </div>

      {dialog === "cancel" && <CancelForm onCancel={() => setDialog("none")} onSubmit={reason => { run("cancel", { reason }); setDialog("none"); }} />}
      {dialog === "complete" && <CompleteForm ride={r} onCancel={() => setDialog("none")} onDone={onClose} />}

      {canAssign && !upcoming && <NearestList ride={r} nearest={nearest} />}
      {upcoming && <p className="muted small">Nearest free cars show from {PREBOOK_LEAD_MIN} minutes before pickup. You can assign a driver ahead below.</p>}
      {canAssign && <DriverAssign ride={r} />}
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
      toast(`Ride #${ride.id} assigned to ${label}`, "success");
      if (res.missingSpecialRequests.length)
        toast(`Missing special requests: ${res.missingSpecialRequests.map(c => c.name).join(", ")}`, "warning");
      if (res.expiredDocuments.length)
        toast(`Expired documents: ${res.expiredDocuments.map(d => `${d.ownerName} ${docLabel(d.documentType)}`).join(", ")}`, "warning");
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
  if (ride.pickupLat == null) return <p className="muted small">Nearest cars need the pickup location.</p>;
  const suggested = suggestion.data?.car ?? null;
  // the suggested car first, then the nearest ones
  const list = suggested ? [suggested, ...(nearest.data ?? []).filter(n => n.feedId !== suggested.feedId)] : nearest.data ?? [];
  return (
    <section className="nearest">
      <h3>Nearest free cars</h3>
      {suggestion.data && (
        <p className={`suggest-line small${suggested ? "" : " warn"}`}>
          {suggested ? <>★ Suggested: <b>{suggested.title}</b> · {suggestionReason(suggestion.data)}</> : suggestionReason(suggestion.data)}
        </p>
      )}
      {nearest.isLoading && <p className="muted small">Searching…</p>}
      {nearest.error && <p className="error small">{nearest.error.message}</p>}
      {nearest.data && list.length === 0 && <p className="muted small">No free car with a known vehicle right now.</p>}
      <ol>
        {list.map(n => (
          <li key={n.feedId} className={`${n.vehicle.id === ride.vehicleId ? "current" : ""}${n.feedId === suggested?.feedId ? " suggested" : ""}`}>
            <div className="eta">{n.etaMin != null ? <><b>{n.etaMin}</b> min</> : "–"}<span>{n.distanceKm} km{n.byRoad ? "" : " air"}</span></div>
            <div className="who">
              <b>{n.feedId === suggested?.feedId ? "★ " : ""}{n.title}</b> · {n.vehicle.registration} <span className="muted">{n.vehicle.make} {n.vehicle.model}</span>
              <div className="small">{n.driver ? n.driver.name : <span className="warn">No driver set for this car</span>}</div>
              {n.missingSpecialRequests.length > 0 && <div className="small warn">Missing: {n.missingSpecialRequests.map(c => c.name).join(", ")}</div>}
            </div>
            <button className="primary" disabled={!n.driver || busy != null || n.vehicle.id === ride.vehicleId}
              onClick={() => n.driver && assign(n.driver.id, n.vehicle.id, `${n.title} (${n.driver.name})`)}>
              {n.vehicle.id === ride.vehicleId ? "Assigned" : busy === n.driver?.id ? "…" : "Assign"}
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
      <h3>Assign a driver</h3>
      <input type="search" placeholder="Name, number or phone" value={text} onChange={e => setText(e.target.value)} aria-label="Find driver" />
      {text.trim().length >= 2 && search.data && drivers.length === 0 && <p className="muted small">No driver found.</p>}
      <ul>
        {drivers.map(d => (
          <li key={d.id}>
            <span>{d.name} {d.surname}{d.driverNumber ? ` (${d.driverNumber})` : ""} <span className="muted small">{d.defaultVehicle ?? "no default car"}</span></span>
            {d.blocked ? <span className="warn small">blocked</span>
              : <button disabled={busy != null || d.id === ride.driverId} onClick={() => { assign(d.id, null, `${d.name} ${d.surname}`); setText(""); }}>
                  {d.id === ride.driverId ? "Assigned" : "Assign"}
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
      <label>Reason<input value={reason} onChange={e => setReason(e.target.value)} maxLength={300} autoFocus placeholder="e.g. client called back" /></label>
      <div className="actions">
        <button className="danger">Cancel the ride</button>
        <button type="button" onClick={onCancel}>Back</button>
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
      toast(`Ride #${ride.id} completed${done.finalPrice != null ? `: ${money(done.finalPrice)}` : ""}`, "success");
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
      <p className="muted small">Leave empty to use the route km and the tariff price.</p>
      <div className="row">
        <label>Km<input inputMode="decimal" value={km} onChange={e => setKm(e.target.value)} placeholder={ride.routeDistanceKm?.toString() ?? ""} autoFocus /></label>
        <label>Waiting min<input inputMode="numeric" value={wait} onChange={e => setWait(e.target.value)} placeholder="0" /></label>
        <label>Price €<input inputMode="decimal" value={price} onChange={e => setPrice(e.target.value)} placeholder="tariff" /></label>
      </div>
      <div className="actions">
        <button className="primary" disabled={busy}>{busy ? "…" : "Complete ride"}</button>
        <button type="button" onClick={onCancel}>Back</button>
      </div>
    </form>
  );
}

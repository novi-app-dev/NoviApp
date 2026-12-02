import { useState, type FormEvent, type ReactNode } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import { useRideStatuses } from "../api/hooks";
import type { RideStatus } from "../api/types";
import { Dialog } from "../components/Dialog";
import { StatusBadge, statusName } from "../components/StatusBadge";
import { useToast } from "../components/Toast";
import { dateTime, money, priceRange } from "../format";
import { locale, t } from "../i18n";
import { canCancelRide, canEditRide, point, rideFilterQuery, useOpenPartnerRides, usePartnerRides, type PartnerMe, type PartnerRide, type RideFilter } from "./api";
import { commissionText, paymentFacts, ReportBar } from "../components/RidePayment";
import { PartnerRideForm } from "./PartnerRideForm";
import { RideMap } from "../components/RideMap";
import { hasRidePrice, RidePrice } from "../components/RidePrice";
import { InvoiceButton } from "../components/InvoiceButton";
import type { LatLng } from "../components/DispatchMap";


const STATUSES: RideStatus[] = ["Ordered", "Assigning", "Assigned", "PickedUp", "Completed", "Cancelled", "NoShow"];
const isoDay = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
const hadDriver = (r: PartnerRide) => r.driver != null || r.assignedAt != null;
const when = (r: PartnerRide) => dateTime(r.pickupAt ?? r.createdAt);

type Open = { kind: "ride"; ride: PartnerRide } | { kind: "form"; ride: PartnerRide | null } | null;

/** Open rides on top (refreshed every 15 s), then all rides by date. External partners order / edit / cancel here. */
export function PartnerRides({ me }: { me: PartnerMe }) {
  const toast = useToast();
  const statuses = useRideStatuses();
  const openRides = useOpenPartnerRides(true);
  const [form, setForm] = useState({ from: isoDay(new Date(Date.now() - 30 * 86400000)), to: isoDay(new Date()), status: "", search: "" });
  const [filter, setFilter] = useState<RideFilter>({ ...form, page: 1 });
  const rides = usePartnerRides(filter, true);
  const [open, setOpen] = useState<Open>(null);
  // driver firm: totals of its drivers' rides (with commission) + Excel / PDF export of the list
  const driverFirm = me.companyType === "Internal";
  const pages = rides.data ? Math.max(1, Math.ceil(rides.data.total / rides.data.pageSize)) : 1;

  function submit(e: FormEvent) {
    e.preventDefault();
    setFilter({ ...form, page: 1 });
  }
  const set = (k: keyof typeof form) => (e: { target: { value: string } }) => setForm(f => ({ ...f, [k]: e.target.value }));

  return (
    <>
      <div className="dash-card">
        <div className="dash-card-head">
          <h2>{t("Open rides")}</h2>
          {me.canOrder && <button className="primary" onClick={() => setOpen({ kind: "form", ride: null })}>{t("Order a taxi")}</button>}
        </div>
        {openRides.error && <p className="error">{(openRides.error as Error).message}</p>}
        {openRides.data?.items.length === 0 && <p className="muted">{t("No open rides.")}</p>}
        {!!openRides.data?.items.length && <RideTable rides={openRides.data.items} onOpen={r => setOpen({ kind: "ride", ride: r })} />}
      </div>

      <form className="search-filters dash-card" onSubmit={submit}>
        <label>{t("From")}{" "}<input type="date" value={form.from} max={form.to || undefined} onChange={set("from")} required /></label>
        <label>{t("To")}{" "}<input type="date" value={form.to} min={form.from || undefined} onChange={set("to")} required /></label>
        <label>{t("Status")}
          <select value={form.status} onChange={set("status")}>
            <option value="">{t("Any")}</option>
            {STATUSES.map(s => <option key={s} value={s}>{statusName(statuses.data, s, true)}</option>)}
          </select>
        </label>
        <label className="grow">{t("Text")}{" "}<input value={form.search} onChange={set("search")} placeholder={t("Address, passenger, driver, note or #ride")} /></label>
        <button className="primary" type="submit">{t("Search")}</button>
      </form>

      {rides.error && <p className="error pad">{(rides.error as Error).message}</p>}
      {rides.data && (
        <div className="dash-card">
          <div className="dash-card-head">
            <h2>{t("{count} rides", { count: rides.data.total.toLocaleString(locale()), n: rides.data.total })}</h2>
            {pages > 1 && (
              <div className="pager">
                <button disabled={filter.page <= 1} onClick={() => setFilter(f => ({ ...f, page: f.page - 1 }))}>{t("‹ Previous")}</button>
                <span className="muted small">{t("Page {page} of {pages}", { page: filter.page, pages })}</span>
                <button disabled={filter.page >= pages} onClick={() => setFilter(f => ({ ...f, page: f.page + 1 }))}>{t("Next ›")}</button>
              </div>
            )}
          </div>
          {driverFirm && <ReportBar base="/api/partner/rides/report" query={rideFilterQuery(filter)} />}
          {rides.data.items.length === 0 ? <p className="muted">{t("No rides match.")}</p>
            : <RideTable rides={rides.data.items} payment={driverFirm} onOpen={r => setOpen({ kind: "ride", ride: r })} />}
        </div>
      )}

      {open?.kind === "ride" && (
        <Dialog label={t("Ride #{id}", { id: open.ride.id })} onBackdrop={() => setOpen(null)}>
          <RideCard ride={open.ride} me={me} onEdit={() => setOpen({ kind: "form", ride: open.ride })} onClose={() => setOpen(null)}
            onCancelled={() => { setOpen(null); toast(t("Ride #{id} cancelled", { id: open.ride.id })); }} />
        </Dialog>
      )}
      {open?.kind === "form" && (
        <Dialog label={open.ride ? t("Edit ride #{id}", { id: open.ride.id }) : t("Order a taxi")}>
          <PartnerRideForm me={me} ride={open.ride} onCancel={() => setOpen(null)}
            onDone={message => { setOpen(null); toast(message); }} />
        </Dialog>
      )}
    </>
  );
}

/** payment = driver firm's list: VAT and commission columns. */
function RideTable({ rides, payment = false, onOpen }: { rides: PartnerRide[]; payment?: boolean; onOpen: (r: PartnerRide) => void }) {
  return (
    <div className="table-scroll">
      <table className="grid search-results">
        <thead>
          <tr><th>#</th><th>{t("When")}</th><th>{t("Status")}</th><th>{t("Passenger")}</th><th>{t("Pickup → destination")}</th><th>{t("Driver")}</th><th className="num">{t("Price")}</th>{payment && <><th className="num">{t("VAT")}</th><th className="num">{t("Commission")}</th></>}</tr>
        </thead>
        <tbody>
          {rides.map(r => (
            <tr key={`${r.archived ? "a" : "m"}${r.id}`} className="clickable" tabIndex={0} onClick={() => onOpen(r)}
              onKeyDown={e => { if (e.key === "Enter") onOpen(r); }}>
              <td>{r.id}</td>
              <td className="nowrap">{when(r)}</td>
              <td><StatusBadge status={r.status} hadDriver={hadDriver(r)} /></td>
              <td>{r.passengerName ?? <span className="muted">–</span>}</td>
              <td>{r.pickupAddress}{r.destinationAddress && <div className="muted small">→ {r.destinationAddress}</div>}</td>
              <td>{r.driver ? `${r.driver}${r.vehicle ? ` · ${r.vehicle}` : ""}` : <span className="muted">–</span>}</td>
              <td className="num"><RidePrice status={r.status} finalPrice={r.finalPrice} estimatedPriceMin={r.estimatedPriceMin} estimatedPriceMax={r.estimatedPriceMax} /></td>
              {payment && <>
                <td className="num">{hasRidePrice(r.status) && r.vatAmount != null ? money(r.vatAmount) : ""}</td>
                <td className="num nowrap">{hasRidePrice(r.status) && r.finalPrice != null ? commissionText(r) : ""}</td>
              </>}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function RideCard({ ride: r, me, onEdit, onClose, onCancelled }: {
  ride: PartnerRide; me: PartnerMe; onEdit: () => void; onClose: () => void; onCancelled: () => void;
}) {
  const qc = useQueryClient();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  async function cancel() {
    const reason = window.prompt(t("Cancel ride #{id}? Reason (optional):", { id: r.id }), "");
    if (reason == null) return;
    setBusy(true);
    setError("");
    try {
      await api(`/api/partner/rides/${r.id}/cancel`, { method: "POST", body: { reason: reason.trim() || null } });
      await qc.invalidateQueries({ queryKey: ["partner", "rides"] });
      onCancelled();
    } catch (err) {
      setError((err as Error).message);
    } finally {
      setBusy(false);
    }
  }

  const facts: [string, ReactNode][] = [
    [t("Status"), <StatusBadge key="s" status={r.status} hadDriver={hadDriver(r)} />],
    [t("Pickup time"), r.pickupAt ? dateTime(r.pickupAt) : t("As soon as possible")],
    [t("Ordered"), `${dateTime(r.createdAt)}${r.orderedBy ? ` · ${r.orderedBy}` : ""}`],
    [t("Pickup"), r.pickupAddress],
    ...r.stops.map((s, i) => [t("Stop {n}", { n: i + 1 }), s.address] as [string, string]),
    [t("Destination"), r.destinationAddress ?? "–"],
    [t("Passenger"), [r.passengerName, r.passengerPhone].filter(Boolean).join(" · ") || "–"],
    [t("Passengers"), r.passengers],
    [t("Driver"), r.driver ? `${r.driver}${r.driverNumber ? ` #${r.driverNumber}` : ""}${r.vehicle ? ` · ${r.vehicle}` : ""}` : "–"],
    [hasRidePrice(r.status) ? t("Ride price") : t("Info price"), <RidePrice key="p" status={r.status} finalPrice={r.finalPrice} estimatedPriceMin={r.estimatedPriceMin} estimatedPriceMax={r.estimatedPriceMax} />],
    ...(hasRidePrice(r.status) && r.estimatedPriceMin != null ? [[t("Info price"), priceRange(r.estimatedPriceMin, r.estimatedPriceMax)] as [string, ReactNode]] : []),
    // the API sends the commission only to driver firms
    ...(hasRidePrice(r.status) ? paymentFacts(r, me.companyType === "Internal").filter(([k]) => k !== t("Paid")) : []),
  ];
  if (r.specialRequests.length) facts.push([t("Special requests"), r.specialRequests.join(", ")]);
  if (r.note) facts.push([t("Note"), r.note]);
  if (r.cancelledAt) facts.push([t("Cancelled"), `${dateTime(r.cancelledAt)}${r.cancelReason ? ` · ${r.cancelReason}` : ""}`]);
  if (r.completedAt) facts.push([t("Completed"), dateTime(r.completedAt)]);

  return (
    <div className="panel">
      <h2>{t("Ride #{id}", { id: r.id })}{r.archived && <span className="muted small"> · {t("archived")}</span>}</h2>
      <div className="ride-view">
        <dl className="partner-facts">
          {facts.map(([k, v]) => <div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}
        </dl>
        <aside className="ride-view-side">
          <RideMap pickup={point(r.pickupLat, r.pickupLng)} destination={point(r.destinationLat, r.destinationLng)}
            stops={r.stops.map(s => point(s.lat, s.lng)).filter((p): p is LatLng => p != null)} />
        </aside>
      </div>
      {me.canOrder && !canEditRide(r) && canCancelRide(r) && (
        <p className="muted small">{t("A car is already on the way: call us to change the ride.")}</p>
      )}
      <p className="error" role="alert">{error}</p>
      <div className="partner-actions">
        <button onClick={onClose}>{t("Close")}</button>
        {me.canOrder && canCancelRide(r) && <button className="danger" disabled={busy} onClick={cancel}>{t("Cancel ride")}</button>}
        {me.canOrder && canEditRide(r) && <button className="primary" disabled={busy} onClick={onEdit}>{t("Edit")}</button>}
        {me.canOrder && r.status === "Completed" && r.finalPrice != null && <InvoiceButton rideId={r.id} partner />}
      </div>
    </div>
  );
}

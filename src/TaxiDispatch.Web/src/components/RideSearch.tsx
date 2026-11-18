import { useMemo, useState, type FormEvent } from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { api, q } from "../api/client";
import type { Paged, Ride, RideStatus } from "../api/types";
import { can } from "../admin/useCrud";
import { money, RIDE_STATUS_LABEL } from "../format";
import { Dialog } from "./Dialog";
import { PageShell } from "./PageShell";

/** An archived ride as the history API returns it (names copied in, no links to the main database). */
interface ArchivedRide {
  id: number; rideAt: string; status: RideStatus; source: string; phone: string | null;
  clientName: string | null; companyName: string | null; passengerName: string | null; passengerPhone: string | null;
  passengers: number; pickupAddress: string; destinationAddress: string | null; pickupAt: string | null;
  zoneName: string | null; standName: string | null;
  routeDistanceKm: number | null; tariffName: string; paymentTypeName: string | null; discountPercent: number | null;
  signatureRequired: boolean; estimatedPriceMin: number | null; estimatedPriceMax: number | null; finalPrice: number | null;
  finalDistanceKm: number | null; waitMinutes: number | null; driverName: string | null; driverNumber: string | null;
  vehicleRegistration: string | null; assignedAt: string | null; pickedUpAt: string | null; completedAt: string | null;
  cancelledAt: string | null; cancelledByName: string | null; cancelReason: string | null; note: string | null;
  specialRequests: string[]; createdByName: string | null; createdAt: string; archivedAt: string;
}

/** One table row, from either source. */
interface Row {
  id: number; at: string; status: RideStatus; who: string; phone: string | null; pickup: string; destination: string | null;
  zone: string | null;
  driver: string | null; payment: string | null; price: number | null; details: [string, string][];
}

type Source = "current" | "archive";
const STATUSES: RideStatus[] = ["Ordered", "Assigned", "PickedUp", "Completed", "Cancelled", "NoShow"];
const PAGE_SIZE = 50;
/** Date with year and time (the archive goes back years). */
const when = (iso: string) => new Date(iso).toLocaleString("sl-SI", { dateStyle: "short", timeStyle: "short" });

const isoDay = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
const addDays = (day: string, n: number) => { const d = new Date(day + "T00:00:00"); d.setDate(d.getDate() + n); return isoDay(d); };
/** Local day start as ISO (the API filters in UTC). */
const dayStart = (day: string) => new Date(day + "T00:00:00").toISOString();

interface Filters {
  from: string; to: string; status: string; phone: string; search: string;
  companyId: string; driverId: string; paymentTypeId: string;
}

/**
 * Ride search: current rides (main database, by pickup time) and, for supervisors, the archive (rides moved to the
 * history database after 90 days). Click a row for all its details.
 */
export function RideSearch() {
  const today = isoDay(new Date());
  const [source, setSource] = useState<Source>("current");
  const [form, setForm] = useState<Filters>({
    from: addDays(today, -7), to: today, status: "", phone: "", search: "", companyId: "", driverId: "", paymentTypeId: "",
  });
  const [filters, setFilters] = useState(form);
  const [page, setPage] = useState(1);
  const [open, setOpen] = useState<Row | null>(null);
  const supervisor = can("supervisor");

  const companies = useQuery({
    queryKey: ["companies-all"], staleTime: 300000,
    queryFn: async () => (await api<Paged<{ id: number; name: string }>>("/api/companies?pageSize=500")).items,
  });
  const drivers = useQuery({
    queryKey: ["drivers-all"], staleTime: 300000,
    queryFn: async () => (await api<Paged<{ id: number; name: string; surname: string; driverNumber: string | null }>>(
      "/api/drivers?pageSize=500&includeInactive=true")).items,
  });
  const paymentTypes = useQuery({
    queryKey: ["payment-types-all"], staleTime: 300000,
    queryFn: () => api<{ id: number; name: string }[]>("/api/paymenttypes"),
  });

  const params = {
    from: filters.from ? dayStart(filters.from) : null,
    to: filters.to ? dayStart(addDays(filters.to, 1)) : null,
    status: filters.status || null, phone: filters.phone.trim() || null, search: filters.search.trim() || null,
    companyId: filters.companyId || null, driverId: filters.driverId || null, paymentTypeId: filters.paymentTypeId || null,
    page, pageSize: PAGE_SIZE,
  };
  const rides = useQuery({
    queryKey: ["ride-search", source, params],
    queryFn: async (): Promise<Paged<Row>> => {
      if (source === "current") {
        const res = await api<Paged<Ride>>(`/api/rides?${q({ ...params, byPickup: true })}`);
        return { ...res, items: res.items.map(fromRide) };
      }
      const res = await api<Paged<ArchivedRide>>(`/api/rides/history?${q(params)}`);
      return { ...res, items: res.items.map(fromArchive) };
    },
    enabled: source === "current" || (!!params.from && !!params.to),
    placeholderData: keepPreviousData,
  });

  const pages = rides.data ? Math.max(1, Math.ceil(rides.data.total / PAGE_SIZE)) : 1;
  const set = (k: keyof Filters) => (e: { target: { value: string } }) => setForm(f => ({ ...f, [k]: e.target.value }));

  function submit(e: FormEvent) {
    e.preventDefault();
    if (source === "archive" && (!form.from || !form.to)) return;
    setFilters(form);
    setPage(1);
  }

  const driverOptions = useMemo(() => (drivers.data ?? [])
    .map(d => [String(d.id), `${d.name} ${d.surname}${d.driverNumber ? ` #${d.driverNumber}` : ""}`] as const)
    .sort((a, b) => a[1].localeCompare(b[1])), [drivers.data]);

  return (
    <PageShell>
      <div className="dash-toolbar">
        <div className="presets" role="group" aria-label="Rides">
          <button className={source === "current" ? "active" : ""} onClick={() => { setSource("current"); setPage(1); }}>Current rides</button>
          {supervisor && <button className={source === "archive" ? "active" : ""} onClick={() => { setSource("archive"); setPage(1); }}
            title="Finished rides older than 90 days (history database)">Archive</button>}
        </div>
        {rides.isFetching && <span className="muted small">Searching…</span>}
      </div>

      <form className="search-filters dash-card" onSubmit={submit}>
        <label>From <input type="date" value={form.from} max={form.to || undefined} onChange={set("from")} required={source === "archive"} /></label>
        <label>To <input type="date" value={form.to} min={form.from || undefined} onChange={set("to")} required={source === "archive"} /></label>
        <label>Status
          <select value={form.status} onChange={set("status")}>
            <option value="">Any</option>
            {STATUSES.map(s => <option key={s} value={s}>{RIDE_STATUS_LABEL[s]}</option>)}
          </select>
        </label>
        <label>Phone <input value={form.phone} onChange={set("phone")} placeholder="041 123 456" inputMode="tel" /></label>
        <label>Company
          <select value={form.companyId} onChange={set("companyId")}>
            <option value="">Any</option>
            {(companies.data ?? []).map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
          </select>
        </label>
        <label>Driver
          <select value={form.driverId} onChange={set("driverId")}>
            <option value="">Any</option>
            {driverOptions.map(([id, name]) => <option key={id} value={id}>{name}</option>)}
          </select>
        </label>
        <label>Payment
          <select value={form.paymentTypeId} onChange={set("paymentTypeId")}>
            <option value="">Any</option>
            {(paymentTypes.data ?? []).map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
          </select>
        </label>
        <label className="grow">Text <input value={form.search} onChange={set("search")} placeholder="Address, passenger, client, note or #ride" /></label>
        <button className="primary" type="submit">Search</button>
      </form>

      {rides.error && <p className="error pad">{(rides.error as Error).message}</p>}
      {rides.data && (
        <div className="dash-card">
          <div className="dash-card-head">
            <h2>{rides.data.total.toLocaleString("sl-SI")} ride{rides.data.total === 1 ? "" : "s"}</h2>
            {pages > 1 && (
              <div className="pager">
                <button disabled={page <= 1} onClick={() => setPage(p => p - 1)}>‹ Previous</button>
                <span className="muted small">Page {page} of {pages}</span>
                <button disabled={page >= pages} onClick={() => setPage(p => p + 1)}>Next ›</button>
              </div>
            )}
          </div>
          {rides.data.items.length === 0 ? <p className="muted">No rides match.</p> : (
            <div className="table-scroll">
              <table className="grid search-results">
                <thead>
                  <tr><th>#</th><th>When</th><th>Status</th><th>Customer</th><th>Pickup → destination</th><th>Driver</th><th>Payment</th><th className="num">Price</th></tr>
                </thead>
                <tbody>
                  {rides.data.items.map(r => (
                    <tr key={r.id} className="clickable" onClick={() => setOpen(r)} tabIndex={0}
                      onKeyDown={e => { if (e.key === "Enter") setOpen(r); }}>
                      <td>{r.id}</td>
                      <td className="nowrap">{when(r.at)}</td>
                      <td><span className={`status-badge ${r.status}`}>{RIDE_STATUS_LABEL[r.status]}</span></td>
                      <td>{r.who}{r.phone && <div className="muted small">{r.phone}</div>}</td>
                      <td>{r.pickup}{r.zone && <span className="chip zone">{r.zone}</span>}{r.destination && <div className="muted small">→ {r.destination}</div>}</td>
                      <td>{r.driver ?? <span className="muted">–</span>}</td>
                      <td>{r.payment ?? <span className="muted">–</span>}</td>
                      <td className="num">{money(r.price)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}

      {open && (
        <Dialog label={`Ride #${open.id}`} onBackdrop={() => setOpen(null)}>
          <div className="panel">
            <div className="panel-head">
              <h2>Ride #{open.id} <span className={`status-badge ${open.status}`}>{RIDE_STATUS_LABEL[open.status]}</span></h2>
              <button className="icon" onClick={() => setOpen(null)} aria-label="Close" autoFocus>×</button>
            </div>
            <dl className="details">
              {open.details.filter(([, v]) => v).map(([k, v]) => <div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}
            </dl>
          </div>
        </Dialog>
      )}
    </PageShell>
  );
}

const yes = (b: boolean) => (b ? "Yes" : "");
const km = (v: number | null) => (v == null ? "" : `${v.toLocaleString("sl-SI")} km`);

function fromRide(r: Ride): Row {
  return {
    id: r.id, at: r.pickupAt ?? r.createdAt, status: r.status,
    who: r.client ?? r.company ?? r.passengerName ?? "", phone: r.passengerPhone,
    pickup: r.pickupAddress, destination: r.destinationAddress, zone: r.zone,
    driver: r.driver ? `${r.driver}${r.driverNumber ? ` #${r.driverNumber}` : ""}` : null,
    payment: r.paymentType, price: r.finalPrice ?? r.estimatedPriceMax,
    details: [
      ["Ordered", when(r.createdAt)], ["Pickup time", r.pickupAt ? when(r.pickupAt) : "As soon as possible"],
      ["Source", r.source], ["Client", r.client ?? ""], ["Company", r.company ?? ""],
      ["Passenger", [r.passengerName, r.passengerPhone].filter(Boolean).join(" · ")], ["Passengers", String(r.passengers)],
      ["Pickup", r.pickupAddress], ["Zone", r.zone ?? ""], ["Stand", r.stand ?? ""],
      ["Destination", r.destinationAddress ?? ""], ["Route", km(r.routeDistanceKm)],
      ["Tariff", r.tariff], ["Payment", r.paymentType ?? ""],
      ["Discount", r.discountPercent ? `${r.discountPercent} %` : ""], ["Signature", yes(r.signatureRequired)],
      ["Estimate", r.estimatedPriceMin != null ? `${money(r.estimatedPriceMin)} – ${money(r.estimatedPriceMax)}` : ""],
      ["Final price", r.finalPrice != null ? money(r.finalPrice) : ""], ["Final km", km(r.finalDistanceKm)],
      ["Waiting", r.waitMinutes ? `${r.waitMinutes} min` : ""],
      ["Driver", r.driver ? `${r.driver}${r.driverNumber ? ` #${r.driverNumber}` : ""}` : ""], ["Vehicle", r.vehicle ?? ""],
      ["Assigned", r.assignedAt ? when(r.assignedAt) : ""], ["Picked up", r.pickedUpAt ? when(r.pickedUpAt) : ""],
      ["Completed", r.completedAt ? when(r.completedAt) : ""], ["Cancelled", r.cancelledAt ? when(r.cancelledAt) : ""],
      ["Cancel reason", r.cancelReason ?? ""], ["Special requests", r.specialRequests.map(c => c.name).join(", ")],
      ["Note", r.note ?? ""],
    ],
  };
}

function fromArchive(r: ArchivedRide): Row {
  return {
    id: r.id, at: r.rideAt, status: r.status,
    who: r.clientName ?? r.companyName ?? r.passengerName ?? "", phone: r.passengerPhone ?? r.phone,
    pickup: r.pickupAddress, destination: r.destinationAddress, zone: r.zoneName,
    driver: r.driverName ? `${r.driverName}${r.driverNumber ? ` #${r.driverNumber}` : ""}` : null,
    payment: r.paymentTypeName, price: r.finalPrice ?? r.estimatedPriceMax,
    details: [
      ["Ordered", when(r.createdAt)], ["Pickup time", r.pickupAt ? when(r.pickupAt) : "As soon as possible"],
      ["Source", r.source], ["Caller", r.phone ?? ""], ["Client", r.clientName ?? ""], ["Company", r.companyName ?? ""],
      ["Passenger", [r.passengerName, r.passengerPhone].filter(Boolean).join(" · ")], ["Passengers", String(r.passengers)],
      ["Pickup", r.pickupAddress], ["Zone", r.zoneName ?? ""], ["Stand", r.standName ?? ""],
      ["Destination", r.destinationAddress ?? ""], ["Route", km(r.routeDistanceKm)],
      ["Tariff", r.tariffName], ["Payment", r.paymentTypeName ?? ""],
      ["Discount", r.discountPercent ? `${r.discountPercent} %` : ""], ["Signature", yes(r.signatureRequired)],
      ["Estimate", r.estimatedPriceMin != null ? `${money(r.estimatedPriceMin)} – ${money(r.estimatedPriceMax)}` : ""],
      ["Final price", r.finalPrice != null ? money(r.finalPrice) : ""], ["Final km", km(r.finalDistanceKm)],
      ["Waiting", r.waitMinutes ? `${r.waitMinutes} min` : ""],
      ["Driver", r.driverName ? `${r.driverName}${r.driverNumber ? ` #${r.driverNumber}` : ""}` : ""],
      ["Vehicle", r.vehicleRegistration ?? ""],
      ["Assigned", r.assignedAt ? when(r.assignedAt) : ""], ["Picked up", r.pickedUpAt ? when(r.pickedUpAt) : ""],
      ["Completed", r.completedAt ? when(r.completedAt) : ""], ["Cancelled", r.cancelledAt ? when(r.cancelledAt) : ""],
      ["Cancelled by", r.cancelledByName ?? ""], ["Cancel reason", r.cancelReason ?? ""],
      ["Special requests", r.specialRequests.join(", ")], ["Note", r.note ?? ""],
      ["Ordered by", r.createdByName ?? ""], ["Archived", when(r.archivedAt)],
    ],
  };
}

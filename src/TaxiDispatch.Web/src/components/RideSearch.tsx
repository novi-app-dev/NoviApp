import { useMemo, useState, type FormEvent, type ReactNode } from "react";
import { keepPreviousData, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, q } from "../api/client";
import type { Paged, Ride, RideStatus } from "../api/types";
import { can } from "../admin/useCrud";
import { duration, money, priceRange, sourceLabel } from "../format";
import { hasRidePrice, RidePrice } from "./RidePrice";
import { InvoiceButton } from "./InvoiceButton";
import { RideEmailLine } from "./RideEmail";
import { StatusBadge, statusName } from "./StatusBadge";
import { Dialog } from "./Dialog";
import { PageShell } from "./PageShell";
import { allCompanies, useCategories, useRideStatuses } from "../api/hooks";
import { RideMap } from "./RideMap";
import { AuditHistory } from "./AuditHistory";
import { commissionText, paymentFacts, ReportBar, type PaymentBreakdown } from "./RidePayment";
import type { LatLng } from "./DispatchMap";

import { t, locale } from "../i18n";
/** An archived ride as the history API returns it (names copied in, no links to the main database). */
interface ArchivedRide {
  id: number; rideAt: string; status: RideStatus; source: string; phone: string | null;
  clientName: string | null; companyId: number | null; mobileUserId?: number | null; companyName: string | null; passengerName: string | null; passengerPhone: string | null;
  passengers: number; pickupAddress: string; destinationAddress: string | null; pickupAt: string | null;
  pickupLat: number | null; pickupLng: number | null; destinationLat: number | null; destinationLng: number | null;
  zoneName: string | null; standName: string | null;
  routeDistanceKm: number | null; tariffName: string; paymentTypeName: string | null; discountPercent: number | null;
  signatureRequired: boolean; estimatedPriceMin: number | null; estimatedPriceMax: number | null; finalPrice: number | null;
  finalDistanceKm: number | null; waitMinutes: number | null; driverName: string | null; driverNumber: string | null;
  vehicleRegistration: string | null; assignedAt: string | null; pickedUpAt: string | null; completedAt: string | null;
  cancelledAt: string | null; cancelledByName: string | null; cancelReason: string | null; note: string | null;
  specialRequests: string[]; stops?: string[]; createdByName: string | null; createdAt: string; archivedAt: string;
  callAnsweredAt?: string | null;
  fullPrice?: number | null; discountAmount?: number | null; vatPercent?: number | null; vatAmount?: number | null;
  netPrice?: number | null; commissionPercent?: number | null; commissionAmount?: number | null; driverMonthlyPayment?: boolean | null;
}

/** One table row, from either source. */
interface Row {
  id: number; at: string; status: RideStatus; hadDriver: boolean; who: string; phone: string | null; pickup: string; destination: string | null;
  zone: string | null;
  driver: string | null; payment: string | null; price: ReactNode; details: [string, ReactNode][];
  /** Payment breakdown; finalPrice null unless the ride has a ride price. */
  money: PaymentBreakdown;
  /** For the map in the ride window. */
  pickupPoint: LatLng | null; destinationPoint: LatLng | null; stopPoints: LatLng[];
  /** Special requests; type null = archived name no longer among the categories. */
  requests: { type: string | null; name: string }[];
  /** The ride has a company / an app user (they get the ride-end email). */
  hasCompany: boolean;
  hasAppUser: boolean;
}

type Source = "current" | "archive";
const STATUSES: RideStatus[] = ["Ordered", "Assigning", "Assigned", "PickedUp", "Completed", "Cancelled", "NoShow", "Deleted"];
const PAGE_SIZE = 50;
/** Date with year and time (the archive goes back years). */
const when = (iso: string) => new Date(iso).toLocaleString(locale(), { dateStyle: "short", timeStyle: "short" });
/** With seconds, for the step times. */
const whenSec = (iso: string) => new Date(iso).toLocaleString(locale(), { dateStyle: "short", timeStyle: "medium" });

/**
 * The ride's steps with seconds and "+m:ss" since the step before (call accepted → ordered → assigned → picked up →
 * completed / cancelled / no-show), then the total from the first step to the last.
 */
export function timeline(steps: [string, string | null | undefined][]): [string, ReactNode][] {
  const known = steps.filter((s): s is [string, string] => !!s[1]);
  const rows: [string, ReactNode][] = known.map(([label, iso], i) => [label, <>{whenSec(iso)}{i > 0 && (
    <span className="step-time">+{duration((new Date(iso).getTime() - new Date(known[i - 1][1]).getTime()) / 1000)}</span>)}</>]);
  if (known.length > 1)
    rows.push([t("Total"), <span className="step-time total">{duration((new Date(known[known.length - 1][1]).getTime() - new Date(known[0][1]).getTime()) / 1000)}</span>]);
  return rows;
}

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
  const statuses = useRideStatuses();
  const qc = useQueryClient();
  const [deleting, setDeleting] = useState(false);

  /** Supervisor removes a finished ride: status Deleted (the row stays; who / when in the change history). */
  async function deleteRide(row: Row) {
    if (!window.confirm(t("Delete ride #{id}? It stays in the database with status Deleted and drops out of reports.", { id: row.id }))) return;
    setDeleting(true);
    try {
      await api(`/api/rides/${row.id}/delete`, { method: "POST" });
      setOpen(null);
      await qc.invalidateQueries({ queryKey: ["ride-search"] });
    } catch (e) {
      window.alert((e as Error).message);
    } finally {
      setDeleting(false);
    }
  }

  const companies = useQuery({
    queryKey: ["companies-all"], staleTime: 300000,
    queryFn: () => allCompanies<{ id: number; name: string }>(),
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
  // totals + export: the same filters without paging
  const { page: _p, pageSize: _ps, ...reportFilters } = params;
  const reportQuery = q(source === "current" ? { ...reportFilters, byPickup: true } : reportFilters);
  const reportBase = source === "current" ? "/api/rides/report" : "/api/rides/history/report";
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
        <div className="presets" role="group" aria-label={t("Rides")}>
          <button className={source === "current" ? "active" : ""} onClick={() => { setSource("current"); setPage(1); }}>{t("Current rides")}</button>
          {supervisor && <button className={source === "archive" ? "active" : ""} onClick={() => { setSource("archive"); setPage(1); }}
            title={t("Finished rides older than 90 days (history database)")}>{t("Archive")}</button>}
        </div>
        {rides.isFetching && <span className="muted small">{t("Searching…")}</span>}
      </div>

      <form className="search-filters dash-card" onSubmit={submit}>
        <label>{t("From")}{" "}<input type="date" value={form.from} max={form.to || undefined} onChange={set("from")} required={source === "archive"} /></label>
        <label>{t("To")}{" "}<input type="date" value={form.to} min={form.from || undefined} onChange={set("to")} required={source === "archive"} /></label>
        <label>{t("Status")}
          <select value={form.status} onChange={set("status")}>
            <option value="">{t("Any")}</option>
            {STATUSES.map(s => <option key={s} value={s}>{statusName(statuses.data, s, true)}</option>)}
          </select>
        </label>
        <label>{t("Phone")}{" "}<input value={form.phone} onChange={set("phone")} placeholder="041 123 456" inputMode="tel" /></label>
        <label>{t("Company")}
          <select value={form.companyId} onChange={set("companyId")}>
            <option value="">{t("Any")}</option>
            {(companies.data ?? []).map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
          </select>
        </label>
        <label>{t("Driver")}
          <select value={form.driverId} onChange={set("driverId")}>
            <option value="">{t("Any")}</option>
            {driverOptions.map(([id, name]) => <option key={id} value={id}>{name}</option>)}
          </select>
        </label>
        <label>{t("Payment")}
          <select value={form.paymentTypeId} onChange={set("paymentTypeId")}>
            <option value="">{t("Any")}</option>
            {(paymentTypes.data ?? []).map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
          </select>
        </label>
        <label className="grow">{t("Text")}{" "}<input value={form.search} onChange={set("search")} placeholder={t("Address, passenger, client, note or #ride")} /></label>
        <button className="primary" type="submit">{t("Search")}</button>
      </form>

      {rides.error && <p className="error pad">{(rides.error as Error).message}</p>}
      {rides.data && (
        <div className="dash-card">
          <div className="dash-card-head">
            <h2>{t("{count} rides", { count: rides.data.total.toLocaleString(locale()), n: rides.data.total })}</h2>
            {pages > 1 && (
              <div className="pager">
                <button disabled={page <= 1} onClick={() => setPage(p => p - 1)}>{t("‹ Previous")}</button>
                <span className="muted small">{t("Page {page} of {pages}", { page, pages })}</span>
                <button disabled={page >= pages} onClick={() => setPage(p => p + 1)}>{t("Next ›")}</button>
              </div>
            )}
          </div>
          {(source === "current" || (params.from && params.to)) && <ReportBar base={reportBase} query={reportQuery} />}
          {rides.data.items.length === 0 ? <p className="muted">{t("No rides match.")}</p> : (
            <div className="table-scroll">
              <table className="grid search-results">
                <thead>
                  <tr><th>#</th><th>{t("When")}</th><th>{t("Status")}</th><th>{t("Customer")}</th><th>{t("Pickup → destination")}</th><th>{t("Driver")}</th><th>{t("Payment")}</th><th className="num">{t("Price")}</th><th className="num">{t("Discount")}</th><th className="num">{t("VAT")}</th>{supervisor && <th className="num">{t("Commission")}</th>}</tr>
                </thead>
                <tbody>
                  {rides.data.items.map(r => (
                    <tr key={r.id} className="clickable" onClick={() => setOpen(r)} tabIndex={0}
                      onKeyDown={e => { if (e.key === "Enter") setOpen(r); }}>
                      <td>{r.id}</td>
                      <td className="nowrap">{when(r.at)}</td>
                      <td><StatusBadge status={r.status} hadDriver={r.hadDriver} /></td>
                      <td>{r.who}{r.phone && <div className="muted small">{r.phone}</div>}</td>
                      <td>{r.pickup}{r.zone && <span className="chip zone">{r.zone}</span>}{r.destination && <div className="muted small">→ {r.destination}</div>}</td>
                      <td>{r.driver ?? <span className="muted">–</span>}</td>
                      <td>{r.payment ?? <span className="muted">–</span>}</td>
                      <td className="num">{r.price}</td>
                      <td className="num">{r.money.finalPrice != null && r.money.discountAmount ? money(r.money.discountAmount) : ""}</td>
                      <td className="num">{r.money.finalPrice != null && r.money.vatAmount != null ? money(r.money.vatAmount) : ""}</td>
                      {supervisor && <td className="num nowrap">{r.money.finalPrice != null ? commissionText(r.money) : ""}</td>}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}

      {open && (
        <Dialog label={t("Ride #{id}", { id: open.id })} onBackdrop={() => setOpen(null)}>
          <div className="panel">
            <div className="panel-head">
              <h2>{t("Ride #{id}", { id: open.id })} <StatusBadge status={open.status} hadDriver={open.hadDriver} /></h2>
              <button className="icon" onClick={() => setOpen(null)} aria-label={t("Close")} autoFocus>×</button>
            </div>
            <div className="ride-view">
              <dl className="details">
                {open.details.filter(([, v]) => v).map(([k, v]) => <div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}
                {paymentFacts(open.money, supervisor).map(([k, v]) => <div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}
              </dl>
              <aside className="ride-view-side">
                <RideMap pickup={open.pickupPoint} destination={open.destinationPoint} stops={open.stopPoints} />
                <RequestBoxes requests={open.requests} />
              </aside>
            </div>
            {open.status === "Completed" && (
              <>{(open.hasCompany || open.hasAppUser) && <RideEmailLine rideId={open.id} company={open.hasCompany} appUser={open.hasAppUser} />}
              <div className="actions"><InvoiceButton rideId={open.id} /></div>
              </>
            )}
            {/* archived rides keep their history under the same id in rides_audit */}
            {supervisor && source === "current" && ["Completed", "Cancelled", "NoShow"].includes(open.status) && (
              <div className="actions">
                <button className="danger" disabled={deleting} onClick={() => deleteRide(open)}>{t("Delete ride…")}</button>
              </div>
            )}
            {supervisor && <AuditHistory entity="rides" id={open.id} />}
          </div>
        </Dialog>
      )}
    </PageShell>
  );
}

const yes = (b: boolean) => (b ? t("Yes") : "");
const km = (v: number | null) => (v == null ? "" : `${v.toLocaleString(locale())} km`);

function fromRide(r: Ride): Row {
  return {
    id: r.id, at: r.pickupAt ?? r.createdAt, status: r.status, hasCompany: r.companyId != null, hasAppUser: r.mobileUserId != null, hadDriver: r.assignedAt != null || r.driverId != null,
    who: r.client ?? r.company ?? r.passengerName ?? "", phone: r.passengerPhone,
    pickup: r.pickupAddress, destination: r.destinationAddress, zone: r.zone,
    driver: r.driver ? `${r.driver}${r.driverNumber ? ` #${r.driverNumber}` : ""}` : null,
    payment: r.paymentType, price: <RidePrice status={r.status} finalPrice={r.finalPrice} estimatedPriceMin={r.estimatedPriceMin} estimatedPriceMax={r.estimatedPriceMax} />,
    details: [
      ...timeline([[t("Call accepted"), r.callAnsweredAt], [t("Ordered"), r.createdAt], [t("Assigned"), r.assignedAt],
        [t("Picked up"), r.pickedUpAt], [t("Completed"), r.completedAt], [r.status === "NoShow" ? t("No-show") : t("Cancelled"), r.cancelledAt]]),
      [t("Pickup time"), r.pickupAt ? when(r.pickupAt) : t("As soon as possible")],
      [t("Source"), sourceLabel(r.source)], [t("Client"), r.client ?? ""], [t("Company"), r.company ?? ""], [t("App user"), r.mobileUser ?? ""],
      [t("Passenger"), [r.passengerName, r.passengerPhone].filter(Boolean).join(" · ")], [t("Passengers"), String(r.passengers)],
      [t("Pickup"), r.pickupAddress], [t("Zone"), r.zone ?? ""], [t("Stand"), r.stand ?? ""],
      [t("Stops on the way"), (r.stops ?? []).map((st, i) => `${i + 1}. ${st.address}`).join(", ")],
      [t("Destination"), r.destinationAddress ?? ""], [t("Route"), km(r.routeDistanceKm)],
      [t("Tariff"), r.tariff], [t("Payment"), r.paymentType ?? ""],
      [t("Discount"), r.discountPercent ? `${r.discountPercent} %` : ""], [t("Signature"), yes(r.signatureRequired)],
      [t("Info price"), priceRange(r.estimatedPriceMin, r.estimatedPriceMax) ?? ""],
      [t("Final km"), km(r.finalDistanceKm)],
      [t("Waiting"), r.waitMinutes ? t("{n} min", { n: r.waitMinutes }) : ""],
      [t("Driver"), r.driver ? `${r.driver}${r.driverNumber ? ` #${r.driverNumber}` : ""}` : ""], [t("Vehicle"), r.vehicle ?? ""],
      [t("Cancel reason"), r.cancelReason ?? ""],
      [t("Note"), r.note ?? ""],
    ],
    money: breakdown(r),
    pickupPoint: point(r.pickupLat, r.pickupLng), destinationPoint: point(r.destinationLat, r.destinationLng),
    stopPoints: (r.stops ?? []).flatMap(s => { const p = point(s.lat, s.lng); return p ? [p] : []; }),
    requests: r.specialRequests.map(c => ({ type: c.type, name: c.name })),
  };
}

/**
 * Special requests in the order form's boxes (blue Driver / green Vehicle), read only. Archived rides keep only names:
 * the type comes from today's categories when the name is unique, else the name goes in a plain box.
 */
function RequestBoxes({ requests }: { requests: Row["requests"] }) {
  const categories = useCategories();
  const typed = requests.map(r => {
    if (r.type) return r;
    const hits = (categories.data ?? []).filter(c => c.name === r.name);
    return { ...r, type: hits.length === 1 ? hits[0].type : null };
  });
  const groups = new Map<string | null, string[]>();
  for (const r of typed) groups.set(r.type, [...(groups.get(r.type) ?? []), r.name]);
  return (
    <fieldset className="requests read-only">
      <legend>{t("Special requests")}</legend>
      {typed.length === 0 ? <p className="muted small">{t("None")}</p>
        : [...groups.entries()].map(([type, names]) => (
          <div key={type ?? "other"} className={`request-group${type === "Driver" ? " driver" : type === "Vehicle" ? " vehicle" : ""}`}>
            {type && <span className="request-type">{t(type)}</span>}
            {names.map(n => <span key={n} className="request-name">{n}</span>)}
          </div>
        ))}
    </fieldset>
  );
}

/** The ride price + its breakdown, only for rides that have a ride price (completed / deleted). */
const breakdown = (r: PaymentBreakdown & { status: RideStatus }): PaymentBreakdown =>
  hasRidePrice(r.status) ? r : { finalPrice: null };

const point = (lat: number | null | undefined, lng: number | null | undefined): LatLng | null =>
  lat != null && lng != null ? [lat, lng] : null;

function fromArchive(r: ArchivedRide): Row {
  return {
    id: r.id, at: r.rideAt, status: r.status, hasCompany: r.companyId != null, hasAppUser: r.mobileUserId != null, hadDriver: r.assignedAt != null || r.driverName != null,
    who: r.clientName ?? r.companyName ?? r.passengerName ?? "", phone: r.passengerPhone ?? r.phone,
    pickup: r.pickupAddress, destination: r.destinationAddress, zone: r.zoneName,
    driver: r.driverName ? `${r.driverName}${r.driverNumber ? ` #${r.driverNumber}` : ""}` : null,
    payment: r.paymentTypeName, price: <RidePrice status={r.status} finalPrice={r.finalPrice} estimatedPriceMin={r.estimatedPriceMin} estimatedPriceMax={r.estimatedPriceMax} />,
    details: [
      ...timeline([[t("Call accepted"), r.callAnsweredAt], [t("Ordered"), r.createdAt], [t("Assigned"), r.assignedAt],
        [t("Picked up"), r.pickedUpAt], [t("Completed"), r.completedAt], [r.status === "NoShow" ? t("No-show") : t("Cancelled"), r.cancelledAt]]),
      [t("Pickup time"), r.pickupAt ? when(r.pickupAt) : t("As soon as possible")],
      [t("Source"), sourceLabel(r.source)], [t("Caller"), r.phone ?? ""], [t("Client"), r.clientName ?? ""], [t("Company"), r.companyName ?? ""],
      [t("Passenger"), [r.passengerName, r.passengerPhone].filter(Boolean).join(" · ")], [t("Passengers"), String(r.passengers)],
      [t("Pickup"), r.pickupAddress], [t("Zone"), r.zoneName ?? ""], [t("Stand"), r.standName ?? ""],
      [t("Stops on the way"), (r.stops ?? []).map((st, i) => `${i + 1}. ${st}`).join(", ")],
      [t("Destination"), r.destinationAddress ?? ""], [t("Route"), km(r.routeDistanceKm)],
      [t("Tariff"), r.tariffName], [t("Payment"), r.paymentTypeName ?? ""],
      [t("Discount"), r.discountPercent ? `${r.discountPercent} %` : ""], [t("Signature"), yes(r.signatureRequired)],
      [t("Info price"), priceRange(r.estimatedPriceMin, r.estimatedPriceMax) ?? ""],
      [t("Final km"), km(r.finalDistanceKm)],
      [t("Waiting"), r.waitMinutes ? t("{n} min", { n: r.waitMinutes }) : ""],
      [t("Driver"), r.driverName ? `${r.driverName}${r.driverNumber ? ` #${r.driverNumber}` : ""}` : ""],
      [t("Vehicle"), r.vehicleRegistration ?? ""],
      [t("Cancelled by"), r.cancelledByName ?? ""], [t("Cancel reason"), r.cancelReason ?? ""],
      [t("Note"), r.note ?? ""],
      [t("Ordered by"), r.createdByName ?? ""], [t("Archived"), when(r.archivedAt)],
    ],
    // archived stops are addresses only (no markers); request types are found by name when the window opens
    money: breakdown(r),
    pickupPoint: point(r.pickupLat, r.pickupLng), destinationPoint: point(r.destinationLat, r.destinationLng), stopPoints: [],
    requests: r.specialRequests.map(name => ({ type: null, name })),
  };
}

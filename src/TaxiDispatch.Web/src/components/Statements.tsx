import { useState } from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { api, download, q } from "../api/client";
import { can } from "../admin/useCrud";
import { money } from "../format";
import { PageShell } from "./PageShell";
import { useToast } from "./Toast";

interface Summary { companyId: number; companyName: string; delayedPayment: boolean; rides: number; total: number; withoutPrice: number }
interface Line {
  rideId: number; rideAt: string; clientName: string | null; passengerName: string | null; pickupAddress: string;
  destinationAddress: string | null; driverName: string | null; vehicle: string | null; paymentType: string | null;
  distanceKm: number | null; waitMinutes: number | null; discountPercent: number | null; price: number | null;
  signatureRequired: boolean; note: string | null; archived: boolean;
}
interface Statement {
  company: { id: number; name: string; address: string | null; email: string | null; delayedPayment: boolean };
  year: number; month: number; lines: Line[]; total: number;
}

const previousMonth = () => {
  const d = new Date();
  d.setDate(1);
  d.setMonth(d.getMonth() - 1);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}`;
};

/**
 * Monthly ride statements per company (completed rides, live + archive) with Excel export. The list of rides to bill;
 * invoices themselves are made in the accounting program. Supervisors and admins.
 */
export function Statements() {
  const toast = useToast();
  const [month, setMonth] = useState(previousMonth);
  const [delayedOnly, setDelayedOnly] = useState(true);
  const [companyId, setCompanyId] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const allowed = can("supervisor");

  const summary = useQuery({
    queryKey: ["statements", month, delayedOnly],
    queryFn: () => api<Summary[]>(`/api/statements?${q({ month, delayedOnly })}`),
    enabled: allowed && !!month,
    placeholderData: keepPreviousData,
  });
  const statement = useQuery({
    queryKey: ["statement", companyId, month],
    queryFn: () => api<Statement>(`/api/statements/${companyId}?${q({ month })}`),
    enabled: allowed && companyId != null && !!month,
  });

  async function save(path: string, name: string) {
    setBusy(true);
    try { await download(path, name); } catch (e) { toast((e as Error).message, "error"); } finally { setBusy(false); }
  }

  const rows = summary.data ?? [];
  const sum = rows.reduce((a, r) => ({ rides: a.rides + r.rides, total: a.total + r.total }), { rides: 0, total: 0 });

  return (
    <PageShell>
      {!allowed ? <p className="pad muted">Statements are for supervisors and admins.</p> : <>
        <div className="dash-toolbar">
          <label className="date">Month <input type="month" value={month} onChange={e => { if (e.target.value) { setMonth(e.target.value); } }} /></label>
          <label className="check"><input type="checkbox" checked={delayedOnly} onChange={e => setDelayedOnly(e.target.checked)} /> Only companies paying monthly</label>
          <button disabled={busy || rows.length === 0} onClick={() => save(`/api/statements/xlsx?${q({ month, delayedOnly })}`, `statements-${month}.xlsx`)}>
            ⬇ Excel, all companies
          </button>
          {summary.isFetching && <span className="muted small">Loading…</span>}
        </div>
        {summary.error && <p className="error pad">{(summary.error as Error).message}</p>}

        <div className="statements">
          <div className="dash-card">
            <div className="dash-card-head"><h2>Companies</h2></div>
            {summary.data && rows.length === 0 && <p className="muted">No completed company rides in this month.</p>}
            {rows.length > 0 && (
              <table className="grid">
                <thead><tr><th>Company</th><th className="num">Rides</th><th className="num">Total</th></tr></thead>
                <tbody>
                  {rows.map(r => (
                    <tr key={r.companyId} className={`clickable${r.companyId === companyId ? " selected" : ""}`} tabIndex={0}
                      onClick={() => setCompanyId(r.companyId)} onKeyDown={e => { if (e.key === "Enter") setCompanyId(r.companyId); }}>
                      <td>
                        {r.companyName}
                        {r.delayedPayment && <span className="chip">monthly</span>}
                        {r.withoutPrice > 0 && <span className="chip warn-chip" title="Completed rides without a final price">{r.withoutPrice} without price</span>}
                      </td>
                      <td className="num">{r.rides}</td>
                      <td className="num">{money(r.total)}</td>
                    </tr>
                  ))}
                </tbody>
                <tfoot><tr><th>Total</th><th className="num">{sum.rides}</th><th className="num">{money(sum.total)}</th></tr></tfoot>
              </table>
            )}
          </div>

          <div className="dash-card">
            {companyId == null ? <p className="muted">Choose a company to see its rides.</p> : statement.data ? <>
              <div className="dash-card-head">
                <h2>{statement.data.company.name} · {String(statement.data.month).padStart(2, "0")}/{statement.data.year}</h2>
                <button disabled={busy} onClick={() => save(`/api/statements/${companyId}/xlsx?${q({ month })}`, `statement-${month}.xlsx`)}>
                  ⬇ Excel
                </button>
              </div>
              {statement.data.company.address && <p className="muted small">{statement.data.company.address}</p>}
              {statement.data.lines.length === 0 ? <p className="muted">No completed rides.</p> : (
                <div className="table-scroll">
                  <table className="grid">
                    <thead><tr><th>Date</th><th>#</th><th>Passenger</th><th>From → to</th><th>Driver</th><th className="num">Km</th><th className="num">Price</th></tr></thead>
                    <tbody>
                      {statement.data.lines.map(l => (
                        <tr key={l.rideId}>
                          <td className="nowrap">{new Date(l.rideAt).toLocaleString("sl-SI", { dateStyle: "short", timeStyle: "short" })}</td>
                          <td>{l.rideId}{l.archived && <span className="muted small" title="Archived ride"> ·a</span>}</td>
                          <td>{[l.clientName, l.passengerName].filter(Boolean).join(" / ")}{l.signatureRequired && <span className="chip">signature</span>}</td>
                          <td>{l.pickupAddress}{l.destinationAddress && <div className="muted small">→ {l.destinationAddress}</div>}</td>
                          <td>{l.driverName ?? "–"}</td>
                          <td className="num">{l.distanceKm?.toLocaleString("sl-SI", { maximumFractionDigits: 1 }) ?? "–"}</td>
                          <td className="num">{l.price == null ? <span className="warn">no price</span> : money(l.price)}</td>
                        </tr>
                      ))}
                    </tbody>
                    <tfoot><tr><th colSpan={6}>Total ({statement.data.lines.length} rides)</th><th className="num">{money(statement.data.total)}</th></tr></tfoot>
                  </table>
                </div>
              )}
            </> : statement.error ? <p className="error">{(statement.error as Error).message}</p> : <p className="muted">Loading…</p>}
          </div>
        </div>
      </>}
    </PageShell>
  );
}

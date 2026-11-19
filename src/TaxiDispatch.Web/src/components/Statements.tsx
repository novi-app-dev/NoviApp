import { useState } from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { api, download, q } from "../api/client";
import { can } from "../admin/useCrud";
import { money } from "../format";
import { PageShell } from "./PageShell";
import { useToast } from "./Toast";

import { t, locale } from "../i18n";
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
      {!allowed ? <p className="pad muted">{t("Statements are for supervisors and admins.")}</p> : <>
        <div className="dash-toolbar">
          <label className="date">{t("Month")}{" "}<input type="month" value={month} onChange={e => { if (e.target.value) { setMonth(e.target.value); } }} /></label>
          <label className="check"><input type="checkbox" checked={delayedOnly} onChange={e => setDelayedOnly(e.target.checked)} />{" "}{t("Only companies paying monthly")}</label>
          <button disabled={busy || rows.length === 0} onClick={() => save(`/api/statements/xlsx?${q({ month, delayedOnly })}`, `statements-${month}.xlsx`)}>
            {t("⬇ Excel, all companies")}
          </button>
          {summary.isFetching && <span className="muted small">{t("Loading…")}</span>}
        </div>
        {summary.error && <p className="error pad">{(summary.error as Error).message}</p>}

        <div className="statements">
          <div className="dash-card">
            <div className="dash-card-head"><h2>{t("Companies")}</h2></div>
            {summary.data && rows.length === 0 && <p className="muted">{t("No completed company rides in this month.")}</p>}
            {rows.length > 0 && (
              <table className="grid">
                <thead><tr><th>{t("Company")}</th><th className="num">{t("Rides")}</th><th className="num">{t("Total")}</th></tr></thead>
                <tbody>
                  {rows.map(r => (
                    <tr key={r.companyId} className={`clickable${r.companyId === companyId ? " selected" : ""}`} tabIndex={0}
                      onClick={() => setCompanyId(r.companyId)} onKeyDown={e => { if (e.key === "Enter") setCompanyId(r.companyId); }}>
                      <td>
                        {r.companyName}
                        {r.delayedPayment && <span className="chip">{t("monthly")}</span>}
                        {r.withoutPrice > 0 && <span className="chip warn-chip" title={t("Completed rides without a final price")}>{r.withoutPrice}{" "}{t("without price")}</span>}
                      </td>
                      <td className="num">{r.rides}</td>
                      <td className="num">{money(r.total)}</td>
                    </tr>
                  ))}
                </tbody>
                <tfoot><tr><th>{t("Total")}</th><th className="num">{sum.rides}</th><th className="num">{money(sum.total)}</th></tr></tfoot>
              </table>
            )}
          </div>

          <div className="dash-card">
            {companyId == null ? <p className="muted">{t("Choose a company to see its rides.")}</p> : statement.data ? <>
              <div className="dash-card-head">
                <h2>{statement.data.company.name} · {String(statement.data.month).padStart(2, "0")}/{statement.data.year}</h2>
                <button disabled={busy} onClick={() => save(`/api/statements/${companyId}/xlsx?${q({ month })}`, `statement-${month}.xlsx`)}>
                  {t("⬇ Excel")}
                </button>
              </div>
              {statement.data.company.address && <p className="muted small">{statement.data.company.address}</p>}
              {statement.data.lines.length === 0 ? <p className="muted">{t("No completed rides.")}</p> : (
                <div className="table-scroll">
                  <table className="grid">
                    <thead><tr><th>{t("Date")}</th><th>#</th><th>{t("Passenger")}</th><th>{t("From → to")}</th><th>{t("Driver")}</th><th className="num">{t("Km")}</th><th className="num">{t("Price")}</th></tr></thead>
                    <tbody>
                      {statement.data.lines.map(l => (
                        <tr key={l.rideId}>
                          <td className="nowrap">{new Date(l.rideAt).toLocaleString(locale(), { dateStyle: "short", timeStyle: "short" })}</td>
                          <td>{l.rideId}{l.archived && <span className="muted small" title={t("Archived ride")}> ·a</span>}</td>
                          <td>{[l.clientName, l.passengerName].filter(Boolean).join(" / ")}{l.signatureRequired && <span className="chip">{t("signature")}</span>}</td>
                          <td>{l.pickupAddress}{l.destinationAddress && <div className="muted small">→ {l.destinationAddress}</div>}</td>
                          <td>{l.driverName ?? "–"}</td>
                          <td className="num">{l.distanceKm?.toLocaleString(locale(), { maximumFractionDigits: 1 }) ?? "–"}</td>
                          <td className="num">{l.price == null ? <span className="warn">{t("no price")}</span> : money(l.price)}</td>
                        </tr>
                      ))}
                    </tbody>
                    <tfoot><tr><th colSpan={6}>{t("Total ({n} rides)", { n: statement.data.lines.length })}</th><th className="num">{money(statement.data.total)}</th></tr></tfoot>
                  </table>
                </div>
              )}
            </> : statement.error ? <p className="error">{(statement.error as Error).message}</p> : <p className="muted">{t("Loading…")}</p>}
          </div>
        </div>
      </>}
    </PageShell>
  );
}

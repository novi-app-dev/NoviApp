import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, download } from "../api/client";
import { dateTime, money } from "../format";
import { locale, t } from "../i18n";
import { InvoiceButton } from "../components/InvoiceButton";

interface StatementMonth { year: number; month: number; rides: number; total: number; withoutPrice: number; current: boolean }
interface StatementLine {
  rideId: number; rideAt: string; passengerName: string | null; clientName: string | null; pickupAddress: string;
  destinationAddress: string | null; driverName: string | null; vehicle: string | null; distanceKm: number | null; price: number | null;
}
interface Statement { year: number; month: number; lines: StatementLine[]; total: number }

const key = (m: { year: number; month: number }) => `${m.year}-${String(m.month).padStart(2, "0")}`;
const monthName = (m: { year: number; month: number }) =>
  new Date(m.year, m.month - 1, 1).toLocaleDateString(locale(), { month: "long", year: "numeric" });

/**
 * "Invoices" tab of external partners: the company's monthly ride statements (completed rides, last 24 months).
 * The invoices themselves come from the accounting program; these are the rides they are based on.
 */
export function PartnerStatements() {
  const months = useQuery({ queryKey: ["partner", "statements"], queryFn: () => api<StatementMonth[]>("/api/partner/statements") });
  const [open, setOpen] = useState<string | null>(null);
  const selected = open ?? (months.data?.[0] ? key(months.data[0]) : null);
  const statement = useQuery({
    queryKey: ["partner", "statements", selected], enabled: selected != null,
    queryFn: () => api<Statement>(`/api/partner/statements/${selected}`),
  });
  const [error, setError] = useState("");

  async function excel(month: string) {
    setError("");
    try { await download(`/api/partner/statements/${month}/xlsx`, `statement-${month}.xlsx`); }
    catch (e) { setError((e as Error).message); }
  }

  return (
    <div className="partner-statements">
      <div className="dash-card">
        <div className="dash-card-head"><h2>{t("Monthly statements")}</h2></div>
        <p className="muted small">{t("Completed rides per month. The invoice is based on this statement.")}</p>
        {months.error && <p className="error">{(months.error as Error).message}</p>}
        {months.data?.length === 0 && <p className="muted">{t("No completed rides in the last two years.")}</p>}
        {!!months.data?.length && (
          <div className="table-scroll">
            <table className="grid">
              <thead><tr><th>{t("Month")}</th><th className="num">{t("Rides")}</th><th className="num">{t("Total")}</th><th></th></tr></thead>
              <tbody>
                {months.data.map(m => (
                  <tr key={key(m)} className={`clickable${key(m) === selected ? " selected" : ""}`} tabIndex={0}
                    onClick={() => setOpen(key(m))} onKeyDown={e => { if (e.key === "Enter") setOpen(key(m)); }}>
                    <td className="nowrap">{monthName(m)}{m.current && <span className="muted small"> · {t("in progress")}</span>}</td>
                    <td className="num">{m.rides}</td>
                    <td className="num">{money(m.total)}{m.withoutPrice > 0 && <div className="muted small">{t("{n} without price", { n: m.withoutPrice })}</div>}</td>
                    <td className="num"><button type="button" onClick={e => { e.stopPropagation(); void excel(key(m)); }}>{t("Excel")}</button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {error && <p className="error">{error}</p>}
      </div>

      {statement.data && (
        <div className="dash-card">
          <div className="dash-card-head">
            <h2>{monthName(statement.data)} · {money(statement.data.total)}</h2>
            <button type="button" className="primary" onClick={() => void excel(key(statement.data!))}>{t("Download Excel")}</button>
          </div>
          <div className="table-scroll">
            <table className="grid search-results">
              <thead>
                <tr><th>#</th><th>{t("When")}</th><th>{t("Passenger")}</th><th>{t("Pickup → destination")}</th><th>{t("Driver")}</th><th className="num">{t("km")}</th><th className="num">{t("Price")}</th><th>{t("Invoice")}</th></tr>
              </thead>
              <tbody>
                {statement.data.lines.map(l => (
                  <tr key={l.rideId}>
                    <td>{l.rideId}</td>
                    <td className="nowrap">{dateTime(l.rideAt)}</td>
                    <td>{l.passengerName ?? l.clientName ?? <span className="muted">–</span>}</td>
                    <td>{l.pickupAddress}{l.destinationAddress && <div className="muted small">→ {l.destinationAddress}</div>}</td>
                    <td>{l.driverName ? `${l.driverName}${l.vehicle ? ` · ${l.vehicle}` : ""}` : <span className="muted">–</span>}</td>
                    <td className="num">{l.distanceKm != null ? l.distanceKm.toLocaleString(locale(), { maximumFractionDigits: 1 }) : "–"}</td>
                    <td className="num">{l.price != null ? money(l.price) : <span className="muted">{t("no price")}</span>}</td>
                    <td>{l.price != null && <InvoiceButton rideId={l.rideId} partner compact />}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </div>
  );
}

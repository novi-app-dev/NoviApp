import { useState, type ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, download } from "../api/client";
import { money } from "../format";
import { t, locale } from "../i18n";

/** Payment breakdown saved on a completed ride (API Services/RidePayment.cs). */
export interface PaymentBreakdown {
  finalPrice: number | null;
  fullPrice?: number | null;
  discountAmount?: number | null;
  vatPercent?: number | null;
  vatAmount?: number | null;
  netPrice?: number | null;
  commissionPercent?: number | null;
  commissionAmount?: number | null;
  driverMonthlyPayment?: boolean | null;
}

const pct = (v: number) => `${v.toLocaleString(locale(), { maximumFractionDigits: 2 })} %`;

/** Commission of one ride as text: "monthly payment", "20 % · 4,00 €" or "". */
export function commissionText(p: PaymentBreakdown): string {
  if (p.driverMonthlyPayment) return t("Monthly payment");
  if (p.commissionPercent == null) return "";
  const amount = p.commissionAmount ?? (p.finalPrice != null ? Math.round(p.finalPrice * p.commissionPercent) / 100 : null);
  return `${pct(p.commissionPercent)} · ${money(amount)}`;
}

/**
 * Detail rows of a completed ride's payment: full price, discount, paid, VAT, net (+ commission when allowed).
 * Empty for rides without a ride price (only completed rides have one).
 */
export function paymentFacts(p: PaymentBreakdown, withCommission: boolean): [string, ReactNode][] {
  if (p.finalPrice == null) return [];
  const rows: [string, ReactNode][] = [];
  if (p.fullPrice != null && p.fullPrice !== p.finalPrice) rows.push([t("Full price"), money(p.fullPrice)]);
  if (p.discountAmount) rows.push([t("Discount"), `− ${money(p.discountAmount)}`]);
  rows.push([t("Paid"), <strong key="paid">{money(p.finalPrice)}</strong>]);
  if (p.vatPercent != null && p.vatAmount != null)
    rows.push([t("VAT {pct}", { pct: pct(p.vatPercent) }), `${money(p.vatAmount)} · ${t("net")} ${money(p.netPrice)}`]);
  if (withCommission && commissionText(p)) rows.push([t("Commission"), commissionText(p)]);
  return rows;
}

/** Sums of a filtered rides list (API RideReportTotals). */
export interface RideTotals {
  rides: number; completed: number; fullPrice: number; discount: number; paid: number; vat: number; net: number;
  commission: number | null;
}

/**
 * Totals of the whole filtered list (all pages) + Excel / PDF export of it. `query` = the list's query string;
 * the API decides whether the commission is included (admin, supervisor, driver firm).
 */
export function ReportBar({ base, query }: { base: string; query: string }) {
  const totals = useQuery({
    queryKey: ["ride-report-totals", base, query],
    queryFn: () => api<RideTotals>(`${base}/totals?${query}`),
  });
  const [busy, setBusy] = useState<string | null>(null);

  async function exportAs(format: "xlsx" | "pdf") {
    setBusy(format);
    try { await download(`${base}/${format}?${query}`, `rides.${format}`); }
    catch (e) { window.alert((e as Error).message); }
    finally { setBusy(null); }
  }

  const s = totals.data;
  return (
    <div className="report-bar">
      {s && (
        <dl className="report-totals">
          <div><dt>{t("Completed")}</dt><dd>{s.completed.toLocaleString(locale())}</dd></div>
          <div><dt>{t("Full price")}</dt><dd>{money(s.fullPrice)}</dd></div>
          <div><dt>{t("Discount")}</dt><dd>{money(s.discount)}</dd></div>
          <div><dt>{t("Paid")}</dt><dd><strong>{money(s.paid)}</strong></dd></div>
          <div><dt>{t("VAT")}</dt><dd>{money(s.vat)}</dd></div>
          <div><dt>{t("Net")}</dt><dd>{money(s.net)}</dd></div>
          {s.commission != null && <div><dt>{t("Commission")}</dt><dd>{money(s.commission)}</dd></div>}
        </dl>
      )}
      <div className="report-export">
        <button type="button" disabled={busy != null} onClick={() => exportAs("xlsx")}>{busy === "xlsx" ? t("Exporting…") : t("Excel")}</button>
        <button type="button" disabled={busy != null} onClick={() => exportAs("pdf")}>{busy === "pdf" ? t("Exporting…") : t("PDF")}</button>
      </div>
    </div>
  );
}

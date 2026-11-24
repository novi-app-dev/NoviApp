import { useState } from "react";
import { api, download } from "../api/client";
import { t } from "../i18n";
import { useToast } from "./Toast";

interface InvoiceDto { id: number; number: string }

/**
 * "Invoice PDF" for a completed ride: issues the ride's numbered invoice the first time (later clicks give the same
 * invoice) and downloads the PDF. partner = through the partner API (own company's rides only).
 */
export function InvoiceButton({ rideId, partner = false, compact = false }: { rideId: number; partner?: boolean; compact?: boolean }) {
  const toast = useToast();
  const [busy, setBusy] = useState(false);
  const [number, setNumber] = useState<string | null>(null);

  async function click(e: React.MouseEvent) {
    e.stopPropagation(); // also used inside clickable table rows
    setBusy(true);
    try {
      const inv = await api<InvoiceDto>(partner ? `/api/partner/rides/${rideId}/invoice` : `/api/invoices/ride/${rideId}`, { method: "POST" });
      setNumber(inv.number);
      await download(partner ? `/api/partner/invoices/${inv.id}/pdf` : `/api/invoices/${inv.id}/pdf`, `invoice-${inv.number}.pdf`);
    } catch (err) {
      toast((err as Error).message, "error");
    } finally {
      setBusy(false);
    }
  }

  return (
    <button type="button" onClick={click} disabled={busy} title={number ? t("Invoice {number}", { number }) : t("Issue and download the invoice")}>
      {busy ? "…" : compact ? t("PDF") : number ? t("Invoice {number}", { number }) : t("Invoice PDF")}
    </button>
  );
}

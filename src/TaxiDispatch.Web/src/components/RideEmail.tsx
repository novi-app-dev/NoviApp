import { useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { RideEmail, RideEmailRecipient } from "../api/types";
import { dateTime } from "../format";
import { t } from "../i18n";
import { useToast } from "./Toast";

/** Text for the latest ride-end email to one recipient (exported for tests). */
export function rideEmailText(e: RideEmail | undefined, recipient: RideEmailRecipient = "Company"): string {
  if (!e) return recipient === "AppUser" ? t("No email to the app user yet") : t("No email to the company yet");
  if (e.status === "Sent") return t("Email to {to} sent {time}", { to: e.toAddress, time: dateTime(e.sentAt) });
  if (e.status === "Failed") return t("Email to {to} failed: {error}", { to: e.toAddress, error: e.lastError ?? "" });
  return e.attempts > 0
    ? t("Email to {to} not sent yet, trying again ({error})", { to: e.toAddress, error: e.lastError ?? "" })
    : t("Email to {to} is being sent", { to: e.toAddress });
}

/** The newest email per recipient (the list comes newest first; exported for tests). */
export function latestPerRecipient(emails: RideEmail[]): Partial<Record<RideEmailRecipient, RideEmail>> {
  const latest: Partial<Record<RideEmailRecipient, RideEmail>> = {};
  for (const e of emails) latest[e.recipient] ??= e;
  return latest;
}

/**
 * The ride-end email (summary, route map, invoice PDF) of a completed ride: one line per recipient (the company, the
 * ride's app user) with what happened to it and a button to send it (again) to their current address. Works for
 * archived rides too.
 */
export function RideEmailLine({ rideId, company = true, appUser = false }: { rideId: number; company?: boolean; appUser?: boolean }) {
  const emails = useQuery({
    queryKey: ["ride-emails", rideId],
    queryFn: () => api<RideEmail[]>(`/api/rides/${rideId}/emails`),
    // while one is on its way, look again shortly
    refetchInterval: q => (q.state.data?.some(e => e.status === "Pending") ? 5000 : false),
  });
  if (emails.isPending) return null;
  const latest = latestPerRecipient(emails.data ?? []);
  return (
    <>
      {(company || latest.Company) && <Line rideId={rideId} recipient="Company" last={latest.Company} />}
      {(appUser || latest.AppUser) && <Line rideId={rideId} recipient="AppUser" last={latest.AppUser} />}
    </>
  );
}

function Line({ rideId, recipient, last }: { rideId: number; recipient: RideEmailRecipient; last: RideEmail | undefined }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [busy, setBusy] = useState(false);

  async function send() {
    setBusy(true);
    try {
      const to = recipient === "AppUser" ? "appUser" : "company";
      const sent = await api<RideEmail>(`/api/rides/${rideId}/email?to=${to}`, { method: "POST" });
      if (sent.status === "Sent") toast(t("Email sent to {to}", { to: sent.toAddress }), "success");
      else toast(rideEmailText(sent, recipient), "error");
      await qc.invalidateQueries({ queryKey: ["ride-emails", rideId] });
    } catch (err) {
      toast((err as Error).message, "error");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className={`ride-email small${last?.status === "Failed" ? " warn" : ""}`}>
      <span>✉ {rideEmailText(last, recipient)}</span>
      <button type="button" className="small" disabled={busy} onClick={send}
        title={recipient === "AppUser"
          ? t("Sends the ride summary with the route map and the invoice to the app user's email address")
          : t("Sends the ride summary with the route map and the invoice to the company's email address")}>
        {busy ? "…" : last ? t("Send again") : t("Send email")}
      </button>
    </div>
  );
}

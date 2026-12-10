import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import { dateTime, docLabel } from "../format";
import { statusName } from "./StatusBadge";
import { useRideStatuses } from "../api/hooks";
import type { RideStatus, RideStatusRow } from "../api/types";
import { t } from "../i18n";

type Json = string | number | boolean | null | Json[] | { [k: string]: Json };

interface AuditChange { field: string; old: Json | null; new: Json | null; hidden: boolean }
interface AuditEntry {
  id: number; kind: string; recordId: number; operation: "insert" | "update" | "delete"; changedAt: string;
  changedById: number | null; changedBy: string | null; changes: AuditChange[]; summary: Record<string, Json> | null;
}

/** Column names (as in the database) → label; anything not listed is shown as its column name. */
const FIELD_LABEL: Record<string, string> = {
  name: t("Name"), surname: t("Surname"), driver_number: t("Driver number"), phone: t("Phone"), email: t("Email"),
  password_hash: t("PIN"), photo: t("Photo"), blocked: t("Blocked"), company_id: t("Company"), note: t("Note"),
  address: t("Address"), birthdate: t("Birth date"), active: t("Active"), deactivated_at: t("Deactivated"),
  deactivated_by_id: t("Deactivated by"), default_vehicle_id: t("Default vehicle"), commission_percent: t("Commission %"),
  registration: t("Registration"), vehicle_number: t("Vehicle number"), make: t("Make"), model: t("Model"), color: t("Colour"),
  year: t("Year"), seats: t("Seats"), vin: t("VIN"),
  status: t("Status"), source: t("Source"), call_id: t("Call"), phone_number_id: t("Phone number"), client_id: t("Client"),
  passenger_name: t("Passenger"), passenger_phone: t("Passenger phone"), passengers: t("Passengers"),
  pickup_address: t("Pickup"), pickup_lat: t("Pickup latitude"), pickup_lng: t("Pickup longitude"),
  destination_address: t("Destination"), destination_lat: t("Destination latitude"), destination_lng: t("Destination longitude"),
  pickup_at: t("Pickup time"), prebook_alert_minutes: t("Send ahead"), route_distance_km: t("Route"),
  route_duration_min: t("Route minutes"), tariff_id: t("Tariff"), payment_type_id: t("Payment"), discount_percent: t("Discount"),
  signature_required: t("Signature"), estimated_price_min: t("Estimate from"), estimated_price_max: t("Estimate to"),
  final_price: t("Final price"), final_distance_km: t("Final km"), wait_minutes: t("Waiting"), driver_id: t("Driver"),
  vehicle_id: t("Vehicle"), assigned_at: t("Assigned"), picked_up_at: t("Picked up"), completed_at: t("Completed"),
  cancelled_at: t("Cancelled"), cancelled_by_id: t("Cancelled by"), cancel_reason: t("Cancel reason"),
  assign_distance_m: t("Distance at assignment (m)"), zone_id: t("Zone"), stand_id: t("Stand"),
  document_type: t("Type"), document_number: t("Number"), licence_categories: t("Licence categories"),
  issued_by: t("Issued by"), issued_on: t("Issued on"), valid_until: t("Valid until"),
  // companies
  short_name: t("Short name"), category: t("Category"), company_type: t("Type"), post_code: t("Post code"),
  tax_id: t("Tax number"), delayed_payment: t("Delayed payment"), default_payment_type_id: t("Default payment type"),
  default_tariff_id: t("Default tariff"), taxable_entity: t("Taxable entity"), default_tax_rate: t("Default tax rate"),
  notes: t("Notes"),
  // tariffs
  start_fee: t("Start fee"), price_km: t("Price per km"), wait_time_hour: t("Waiting per hour"),
  min_distance: t("Minimum distance"), price_estimation_percentage_margin: t("Estimate margin %"), is_default: t("Default"),
  // users
  username: t("Username"), full_name: t("Full name"), extension: t("Phone extension"), language: t("Language"),
  role_id: t("Role"), partner_can_see_rides: t("May see the rides of the company's drivers"),
  disabled_at: t("Disabled"), disabled_by_id: t("Disabled by"),
  // payment types
  code: t("Code"), call_center: t("Call center can choose it"), user: t("Customers can choose it in the app"),
  // system settings (app_settings keys)
  CommissionPercent: t("Default commission %"),
  DocumentWarnDays: `${t("Document warnings")} – ${t("Warn days ahead")}`,
  OrderFormTabOrder: t("Order form – Tab and Enter order"),
  PrebookAlertOptions: `${t("Pre-booked rides")} – ${t("Choices (minutes)")}`,
  PrebookAlertDefault: `${t("Pre-booked rides")} – ${t("Preselected")}`,
  RideOfferTimeoutSeconds: `${t("Ride offers")} – ${t("Time to answer (seconds)")}`,
  ShiftTimeoutMinutes: `${t("Driver shifts")} – ${t("End a silent shift after (minutes)")}`,
};

/** Same column, other meaning per record kind. */
const KIND_FIELD_LABEL: Record<string, Record<string, string>> = {
  user: { password_hash: t("Password") },
  invoice_settings: {
    issuer_name: t("Company name"), post_city: t("Post code and town"), vat_id: t("VAT ID"),
    registration_number: t("Registration number"), iban: "IBAN", bank: t("Bank"), swift: "SWIFT", web: t("Web"),
    footer_text: t("Footer text"), vat_percent: t("VAT % included in ride prices"), number_prefix: t("Invoice number prefix"),
    due_days: t("Days to pay (companies paying monthly)"), logo: t("Logo"), logo_content_type: t("Logo"),
  },
  mail_settings: { host: t("Server"), port: t("Port"), security: t("Security"), user_name: t("User"), from_address: t("From address") },
};

const KIND_LABEL: Record<string, string> = {
  driver: t("Driver"), vehicle: t("Vehicle"), ride: t("Ride"),
  driver_document: t("Document"), vehicle_document: t("Document"),
  company: t("Company"), company_category: t("Special request"), tariff: t("Tariff"), user: t("User"),
  payment_type: t("Payment type"), setting: t("Setting"), invoice_settings: t("Invoices"), mail_settings: t("Email server (SMTP)"),
};

/** Screens whose history mixes record kinds, so each line says which. */
const MIXED: AuditEntity[] = ["drivers", "vehicles", "companies", "settings"];

export type AuditEntity = "drivers" | "vehicles" | "rides" | "companies" | "tariffs" | "users" | "paymenttypes" | "settings";

const pascal = (s: string) => s.replace(/(^|_)([a-z])/g, (_, __, c: string) => c.toUpperCase());
const ISO_TIME = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/;
const ISO_DAY = /^\d{4}-\d{2}-\d{2}$/;

// status names from ride_statuses (a cancelled ride shows as Cancelled; Unprocessed needs the driver, not known here)
let statusRows: RideStatusRow[] | undefined;

function show(field: string, v: Json | null): string {
  if (v == null || v === "") return "–";
  if (typeof v === "boolean") return v ? t("Yes") : t("No");
  if (typeof v === "string") {
    if (field === "status") return statusName(statusRows, pascal(v) as RideStatus, true);
    if (field === "document_type") return docLabel(pascal(v));
    if (ISO_TIME.test(v)) return dateTime(v);
    if (ISO_DAY.test(v)) return new Date(v + "T00:00:00").toLocaleDateString();
    return v;
  }
  return typeof v === "object" ? JSON.stringify(v) : String(v);
}

function summaryText(kind: string, s: Record<string, Json> | null) {
  if (!s || kind === "setting") return "";
  if (kind === "company_category") return [s.category as string | null, s.category_type ? t(s.category_type as string) : null].filter(Boolean).join(" · ");
  return [s.document_type ? show("document_type", s.document_type) : null, s.document_number as string | null,
    s.valid_until ? t("valid until {date}", { date: show("valid_until", s.valid_until) }) : null].filter(Boolean).join(" · ");
}

function opText(e: AuditEntry) {
  if (e.kind === "company_category") return e.operation === "delete" ? t("removed") : t("added");
  if (e.kind === "setting" && e.operation === "delete") return t("back to the default");
  return e.operation === "insert" ? t("created") : e.operation === "delete" ? t("deleted") : t("changed");
}

/**
 * Change history of a record from the shadow tables (driver / vehicle with documents, ride, company with its special
 * requests, tariff, user, payment type), or of the system settings (no id): newest first, who and when, each changed
 * field old → new. Supervisors only (users: admins; the API says 403 otherwise). Collapsed until opened.
 */
export function AuditHistory({ entity, id }: { entity: AuditEntity; id?: number }) {
  const [open, setOpen] = useState(false);
  statusRows = useRideStatuses().data;
  const history = useQuery({
    queryKey: ["audit", entity, id],
    queryFn: () => api<AuditEntry[]>(id == null ? `/api/audit/${entity}` : `/api/audit/${entity}/${id}`),
    enabled: open,
  });
  return (
    <section className="audit">
      <button type="button" className="audit-toggle" onClick={() => setOpen(o => !o)} aria-expanded={open}>
        {open ? "▾" : "▸"} {t("History of changes")}
      </button>
      {open && (history.isPending ? <p className="muted small">{t("Loading…")}</p>
        : history.error ? <p className="error small">{(history.error as Error).message}</p>
        : history.data.length === 0 ? <p className="muted small">{t("No changes recorded yet.")}</p>
        : (
          <ol className="audit-list">
            {history.data.map(e => (
              <li key={`${e.kind}-${e.id}`}>
                <div className="audit-head">
                  <span className="audit-when">{dateTime(e.changedAt)}</span>
                  <b>{e.changedBy ?? t("System")}</b>
                  <span className={`audit-op ${e.operation}`}>{opText(e)}</span>
                  {MIXED.includes(entity) && <span className="muted">{KIND_LABEL[e.kind] ?? e.kind}</span>}
                  {e.summary && <span className="muted">{summaryText(e.kind, e.summary)}</span>}
                </div>
                {e.changes.length > 0 && (
                  <ul className="audit-changes">
                    {e.changes.map(c => (
                      <li key={c.field}>
                        <span className="audit-field">{KIND_FIELD_LABEL[e.kind]?.[c.field] ?? FIELD_LABEL[c.field] ?? c.field}</span>
                        {c.hidden ? <span className="muted">{t("changed")}</span>
                          : <><span className="audit-old">{show(c.field, c.old)}</span> → <span className="audit-new">{show(c.field, c.new)}</span></>}
                      </li>
                    ))}
                  </ul>
                )}
              </li>
            ))}
          </ol>
        ))}
    </section>
  );
}

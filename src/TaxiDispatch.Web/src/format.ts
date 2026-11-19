import type { CarSuggestion, Ride, RideStatus, UnitStatusName } from "./api/types";

export const time = (iso: string | null | undefined) =>
  iso ? new Date(iso).toLocaleTimeString("sl-SI", { hour: "2-digit", minute: "2-digit" }) : "–";

export const dateTime = (iso: string | null | undefined) =>
  iso ? new Date(iso).toLocaleString("sl-SI", { day: "numeric", month: "numeric", hour: "2-digit", minute: "2-digit" }) : "–";

export const money = (v: number | null | undefined) => (v == null ? "–" : v.toLocaleString("sl-SI", { style: "currency", currency: "EUR" }));

export const priceRange = (min: number | null, max: number | null) =>
  min == null ? null : min === max ? money(min) : `${money(min)} – ${money(max)}`;

/** Whole minutes since an ISO time. */
export const minutesSince = (iso: string, now: number) => Math.max(0, Math.floor((now - new Date(iso).getTime()) / 60000));

export const RIDE_STATUS_LABEL: Record<RideStatus, string> = {
  Ordered: "Ordered", Assigned: "Assigned", PickedUp: "Picked up", Completed: "Completed", Cancelled: "Cancelled", NoShow: "No-show",
};

export const UNIT_STATUSES: [UnitStatusName, string][] = [
  ["free", "Free"], ["assigning", "Assigning"], ["to_customer", "To customer"],
  ["with_customer", "With customer"], ["offline", "Offline"], ["unknown", "Unknown"],
];

/** Who the ride is for, as one line. */
export const rideWho = (r: Ride) =>
  [r.passengerName ?? r.client, r.company].filter(Boolean).join(" · ") || r.passengerPhone || "Unknown passenger";

/** Pre-booked = pickup more than 15 minutes after the order. */
export const isPrebooked = (r: Ride) =>
  r.pickupAt != null && new Date(r.pickupAt).getTime() - new Date(r.createdAt).getTime() > 15 * 60000;

/** A pre-booking stays in the pre-booked list until this many minutes before pickup. */
export const PREBOOK_LEAD_MIN = 30;

/** Ordered / assigned ride whose pickup is more than PREBOOK_LEAD_MIN minutes away. */
export const isUpcomingPrebooking = (r: Ride, now: number) =>
  (r.status === "Ordered" || r.status === "Assigned") && r.pickupAt != null
  && new Date(r.pickupAt).getTime() - now > PREBOOK_LEAD_MIN * 60000;

/** "Today", "Tomorrow" or e.g. "Wed 18. 11." for the pre-booked list. */
export function dayLabel(iso: string, now: number) {
  const d = new Date(iso), today = new Date(now);
  const days = Math.round((new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime()
    - new Date(today.getFullYear(), today.getMonth(), today.getDate()).getTime()) / 86400000);
  if (days === 0) return "Today";
  if (days === 1) return "Tomorrow";
  return d.toLocaleDateString("en-GB", { weekday: "short" }) + " " + d.toLocaleDateString("sl-SI", { day: "numeric", month: "numeric" });
}

/** datetime-local input value (local time) ⇄ ISO string. */
export const toLocalInput = (iso: string | null) => {
  if (!iso) return "";
  const d = new Date(iso);
  d.setMinutes(d.getMinutes() - d.getTimezoneOffset());
  return d.toISOString().slice(0, 16);
};
export const fromLocalInput = (value: string) => (value ? new Date(value).toISOString() : null);

/** Driver / vehicle document types as the API names them. */
export const DOCUMENT_LABEL: Record<string, string> = {
  DrivingLicence: "driving licence", TaxiPermit: "taxi permit",
  Registration: "registration", Insurance: "insurance", TechnicalInspection: "technical inspection", TaxiLicence: "taxi licence",
};
export const docLabel = (type: string) => DOCUMENT_LABEL[type] ?? type;

const ordinal = (n: number) => `${n}${n % 10 === 1 && n % 100 !== 11 ? "st" : n % 10 === 2 && n % 100 !== 12 ? "nd" : n % 10 === 3 && n % 100 !== 13 ? "rd" : "th"}`;

/** Why this car is suggested, for the dispatcher: "1st in line at S - BTC", "in zone BEŽIGRAD", "nearest free car"… */
export function suggestionReason(s: CarSuggestion): string {
  const pos = s.queuePosition != null ? `${ordinal(s.queuePosition)} in line` : "in line";
  switch (s.source) {
    case "Stand": return `${pos} at ${s.area}`;
    case "BackupStand": return `${pos} at backup stand ${s.area}`;
    case "Zone": return `in zone ${s.area}`;
    case "BackupZone": return `in backup zone ${s.area}`;
    case "Nearest": return "nearest free car";
    default: return "no free car with a driver";
  }
}

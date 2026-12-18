import type { CarSuggestion, Ride, RideSource, RideStatus, UnitStatusName } from "./api/types";

import { currentLang, locale, t } from "./i18n";
export const time = (iso: string | null | undefined) =>
  iso ? new Date(iso).toLocaleTimeString(locale(), { hour: "2-digit", minute: "2-digit" }) : "–";

export const dateTime = (iso: string | null | undefined) =>
  iso ? new Date(iso).toLocaleString(locale(), { day: "numeric", month: "numeric", hour: "2-digit", minute: "2-digit" }) : "–";

export const money = (v: number | null | undefined) => (v == null ? "–" : v.toLocaleString(locale(), { style: "currency", currency: "EUR" }));

export const priceRange = (min: number | null, max: number | null) =>
  min == null ? null : min === max ? money(min) : `${money(min)} – ${money(max)}`;

/** Whole minutes since an ISO time. */
export const minutesSince = (iso: string, now: number) => Math.max(0, Math.floor((now - new Date(iso).getTime()) / 60000));

export const RIDE_STATUS_LABEL: Record<RideStatus, string> = {
  Ordered: t("Ordered"), Assigning: t("Car offered"), Assigned: t("Assigned"), PickedUp: t("Picked up"), Completed: t("Completed"),
  Cancelled: t("Cancelled"), NoShow: t("No-show"), Deleted: t("Deleted"),
};

export const UNIT_STATUSES: [UnitStatusName, string][] = [
  ["free", t("Free")], ["assigning", t("Assigning")], ["to_customer", t("To customer")],
  ["with_customer", t("With customer")], ["offline", t("Offline")], ["unknown", t("Unknown")],
];

/** Who the ride is for, as one line. */
export const rideWho = (r: Ride) =>
  [r.passengerName ?? r.client, r.company].filter(Boolean).join(" · ") || r.passengerPhone || t("Unknown passenger");

/** Pre-booked = pickup more than 15 minutes after the order. */
export const isPrebooked = (r: Ride) =>
  r.pickupAt != null && new Date(r.pickupAt).getTime() - new Date(r.createdAt).getTime() > 15 * 60000;

/** "Send ahead" minutes when a ride has none saved (rides from before the setting existed). */
export const PREBOOK_ALERT_FALLBACK = 15;

/** Minutes before pickup when this pre-booking must be sent to the drivers (it turns red then). */
export const prebookAlertMinutes = (r: Ride) => r.prebookAlertMinutes ?? PREBOOK_ALERT_FALLBACK;

/** In the board's Pre-booked list: waiting for a car with a pickup time still ahead (a car assigned takes it out). */
export const inPrebookList = (r: Ride, now: number) =>
  r.status === "Ordered" && r.pickupAt != null && new Date(r.pickupAt).getTime() > now;

/** Pre-booking whose "send ahead" time has come: red in the Pre-booked list. */
export const isPrebookDue = (r: Ride, now: number) =>
  inPrebookList(r, now) && new Date(r.pickupAt!).getTime() - now <= prebookAlertMinutes(r) * 60000;

/** Ordered / assigned ride whose pickup is further away than its "send ahead" minutes: off the map, no nearest cars yet. */
export const isUpcomingPrebooking = (r: Ride, now: number) =>
  (r.status === "Ordered" || r.status === "Assigning" || r.status === "Assigned") && r.pickupAt != null
  && new Date(r.pickupAt).getTime() - now > prebookAlertMinutes(r) * 60000;

/** "Today", "Tomorrow" or e.g. "Wed 18. 11." for the pre-booked list. */
export function dayLabel(iso: string, now: number) {
  const d = new Date(iso), today = new Date(now);
  const days = Math.round((new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime()
    - new Date(today.getFullYear(), today.getMonth(), today.getDate()).getTime()) / 86400000);
  if (days === 0) return t("Today");
  if (days === 1) return t("Tomorrow");
  return d.toLocaleDateString("en-GB", { weekday: "short" }) + " " + d.toLocaleDateString(locale(), { day: "numeric", month: "numeric" });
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
  DrivingLicence: t("driving licence"), TaxiPermit: t("taxi permit"),
  Registration: t("registration"), Insurance: t("insurance"), TechnicalInspection: t("technical inspection"), TaxiLicence: t("taxi licence"),
};
export const docLabel = (type: string) => DOCUMENT_LABEL[type] ?? type;

const ordinalEn = (n: number) => `${n}${n % 10 === 1 && n % 100 !== 11 ? "st" : n % 10 === 2 && n % 100 !== 12 ? "nd" : n % 10 === 3 && n % 100 !== 13 ? "rd" : "th"}`;
const ordinal = (n: number) => (currentLang() === "en" ? ordinalEn(n) : `${n}.`);

/** Why this car is suggested, for the dispatcher: "1st in line at S - BTC", "in zone BEŽIGRAD", "nearest free car"… */
export function suggestionReason(s: CarSuggestion): string {
  const n = s.queuePosition;
  switch (s.source) {
    case "Stand": return n != null ? t("{pos} in line at {area}", { pos: ordinal(n), area: s.area, n }) : t("in line at {area}", { area: s.area });
    case "BackupStand": return n != null ? t("{pos} in line at backup stand {area}", { pos: ordinal(n), area: s.area, n }) : t("in line at backup stand {area}", { area: s.area });
    case "Zone": return t("in zone {area}", { area: s.area });
    case "BackupZone": return t("in backup zone {area}", { area: s.area });
    case "Nearest": return t("nearest free car");
    default: return t("no free car with a driver");
  }
}

/** The chat platforms a customer can order from (chat bots); names are not translated. */
export const CHAT_SOURCES: Partial<Record<RideSource, string>> = { Telegram: "Telegram", Whatsapp: "WhatsApp", Viber: "Viber", Signal: "Signal" };

/** How a ride was ordered, for the screens. */
export function sourceLabel(source: RideSource | string): string {
  switch (source) {
    case "Phone": return t("Phone");
    case "App": return t("App");
    case "Web": return t("Web");
    case "Street": return t("Street pickup");
    default: return CHAT_SOURCES[source as RideSource] ?? source;
  }
}

/** A short distance: "35 m", "1.2 km" (from 1000 m, one decimal). */
export function metres(m: number) {
  const v = Math.max(0, Math.round(m));
  return v < 1000 ? `${v} m` : `${(v / 1000).toLocaleString(locale(), { maximumFractionDigits: 1 })} km`;
}

/** Seconds as m:ss, or h:mm:ss from an hour (a pre-booking can wait days between steps). */
export function duration(seconds: number) {
  const s = Math.max(0, Math.round(seconds));
  const h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), sec = String(s % 60).padStart(2, "0");
  return h > 0 ? `${h}:${String(m).padStart(2, "0")}:${sec}` : `${m}:${sec}`;
}

/** When a waiting customer started waiting: the order time, or the pickup time of a pre-booking when that is later. */
export function waitingSince(r: Pick<Ride, "createdAt" | "pickupAt">): number {
  const created = Date.parse(r.createdAt);
  const pickup = r.pickupAt ? Date.parse(r.pickupAt) : NaN;
  return Number.isFinite(pickup) && pickup > created ? pickup : created;
}

/** Waiting time on a map pin: "45s" under a minute, "4'" up to 99 min, "2h" up to a day, then "6d"; null = not waiting yet. */
export function waitLabel(seconds: number): string | null {
  if (seconds < 0) return null;
  if (seconds < 60) return `${Math.floor(seconds)}s`;
  const min = Math.floor(seconds / 60);
  if (min < 100) return `${min}'`;
  return min < 24 * 60 ? `${Math.floor(min / 60)}h` : `${Math.floor(min / 1440)}d`;
}

/** Pin colour by waiting time (user's choice): short < 3 min (green), medium < 8 min (amber), long (red). */
export function waitLevel(seconds: number): "short" | "medium" | "long" {
  return seconds < 180 ? "short" : seconds < 480 ? "medium" : "long";
}


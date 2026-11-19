// Order form keyboard order: which fields Tab / Enter visit and in what order. The customer sets it on the admin
// "System settings" page (app setting OrderFormTabOrder); without a setting every field is visited as laid out.

import { t } from "./i18n";

/** Every stop of the order form, in the order it is laid out (= the built-in Tab order). */
export const ORDER_FORM_FIELDS: [key: string, label: string][] = [
  ["phone", t("Phone")],
  ["passengerName", t("Passenger name")],
  ["passengers", t("Passengers")],
  ["pickup", t("Pickup")],
  ["stand", t("Stand")],
  ["zone", t("Zone")],
  ["destination", t("Destination")],
  ["note", t("Note for the driver")],
  ["company", t("Company")],
  ["pickupTime", t("Pickup time")],
  ["tariff", t("Tariff")],
  ["payment", t("Payment")],
  ["requests", t("Special requests")],
  ["submit", t("Order ride button")],
];

export const DEFAULT_TAB_ORDER = ORDER_FORM_FIELDS.map(([key]) => key);

export const fieldLabel = (key: string) => ORDER_FORM_FIELDS.find(([k]) => k === key)?.[1] ?? key;

/** The setting as the form uses it: unknown keys dropped, null / empty = built-in order. */
export function effectiveTabOrder(setting: string[] | null | undefined): string[] {
  const known = (setting ?? []).filter(k => DEFAULT_TAB_ORDER.includes(k));
  return known.length ? known : DEFAULT_TAB_ORDER;
}

/**
 * The stop to go to from `current` (a field key, or null when focus is on something that isn't a stop) one step
 * forward / back, skipping stops not on screen. Wraps around. `after` = for a non-stop: the first stop that follows
 * it on the page (so Tab still moves on sensibly).
 */
export function nextStop(order: string[], present: (key: string) => boolean, current: string | null, back: boolean,
  after?: string | null): string | null {
  const stops = order.filter(present);
  if (!stops.length) return null;
  let i = current != null ? stops.indexOf(current) : -1;
  if (i < 0) {
    const a = after != null ? stops.indexOf(after) : -1;
    if (a >= 0) return back ? stops[(a - 1 + stops.length) % stops.length] : stops[a];
    return back ? stops[stops.length - 1] : stops[0];
  }
  i = back ? (i - 1 + stops.length) % stops.length : (i + 1) % stops.length;
  return stops[i];
}

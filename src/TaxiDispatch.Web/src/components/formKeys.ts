import type { KeyboardEvent } from "react";
import { nextStop } from "../tabOrder";

// Keyboard movement in the order form: Tab / Shift+Tab and Enter go through the configured stops (elements marked
// data-field="<key>") instead of the browser's own order. Enter on a button still clicks it (Order ride submits),
// Shift+Enter in the note adds a line, Enter in an address / company suggestion list chooses and moves on.

const INPUTS = "input:not([type=hidden]):not(:disabled), select:not(:disabled), textarea:not(:disabled)";

const stopOf = (form: HTMLElement, key: string) => form.querySelector<HTMLElement>(`[data-field="${key}"]`);

/** What can take focus in a stop: the button itself, else its inputs (not its small helper buttons like 📍 / ×). */
function focusables(stop: HTMLElement | null): HTMLElement[] {
  if (!stop) return [];
  if (stop instanceof HTMLButtonElement) return stop.disabled ? [] : [stop];
  return [...stop.querySelectorAll<HTMLElement>(INPUTS)].filter(el => el.getClientRects().length > 0);
}

/** Focuses the first (or, going back, the last) input of a stop. Returns false when it has none. */
export function focusStop(form: HTMLElement, key: string, last = false): boolean {
  const list = focusables(stopOf(form, key));
  const el = last ? list[list.length - 1] : list[0];
  el?.focus();
  return !!el;
}

/** The first stop of the order that is on screen (where the form starts). */
export function focusFirstStop(form: HTMLElement, order: string[]) {
  for (const key of order) if (focusStop(form, key)) return;
}

export function handleFormKeys(e: KeyboardEvent<HTMLFormElement>, order: string[]) {
  const isTab = e.key === "Tab";
  const isEnter = e.key === "Enter" && !e.ctrlKey && !e.altKey && !e.metaKey;
  if (!isTab && !isEnter) return;
  const t = e.target as HTMLElement;
  const form = e.currentTarget;
  if (isEnter) {
    if (t instanceof HTMLButtonElement || t instanceof HTMLAnchorElement) return; // a button: click it
    if (t instanceof HTMLTextAreaElement && e.shiftKey) return;                     // new line in the note
    if (e.defaultPrevented && t.getAttribute("role") !== "combobox") return;        // handled by the field itself
  }
  const back = isTab && e.shiftKey;
  const stop = t.closest<HTMLElement>("[data-field]");
  const key = stop && form.contains(stop) ? stop.dataset.field ?? null : null;

  // inside a stop with several inputs (pickup time, special requests): go through them first
  if (stop) {
    const list = focusables(stop);
    const i = list.indexOf(t);
    const j = back ? i - 1 : i + 1;
    if (i >= 0 && j >= 0 && j < list.length) { e.preventDefault(); list[j].focus(); return; }
  }
  // focus on something that isn't a stop (clicked there): continue from the first stop after it on the page
  const after = key == null
    ? order.find(k => { const el = stopOf(form, k); return !!el && !!(t.compareDocumentPosition(el) & Node.DOCUMENT_POSITION_FOLLOWING); }) ?? null
    : null;
  const next = nextStop(order, k => focusables(stopOf(form, k)).length > 0, key, back, after);
  if (!next) return;
  e.preventDefault();
  focusStop(form, next, back);
}

// The call center window (/dispatch/) and the map window (/dispatch/map) run on two monitors in the same browser.
// They talk over a BroadcastChannel (same origin only, nothing leaves the browser).
import { useEffect, useRef } from "react";
import type { Draft, LatLng } from "./components/DispatchMap";
import type { NearestUnit } from "./api/types";

/** What the map window shows, sent by the call center window whenever it changes. */
export interface DispatchState {
  selectedRideId: number | null;
  nearest: NearestUnit[] | null;
  draft: Draft | null;
  picking: boolean;
}

export type SyncMessage =
  | { type: "state"; state: DispatchState }   // call center → map
  | { type: "hello" }                           // map opened: call center answers with its state
  | { type: "bye" }                             // call center window closed / reloaded: map says hello again
  | { type: "mapBye" }                          // map window closed
  | { type: "select"; rideId: number }         // map → call center: ride pin clicked
  | { type: "pick"; point: LatLng }            // map → call center: address clicked on the map
  | { type: "cancelPick" }                      // map → call center: Esc while picking
  | { type: "token"; token: string | null };   // login / logout in either window

const channel: BroadcastChannel | null = typeof BroadcastChannel === "undefined" ? null : new BroadcastChannel("taxi-dispatch");

export const send = (m: SyncMessage) => channel?.postMessage(m);

/** Calls the handler for every message from the other window (the latest handler, without re-subscribing). */
export function useSync(handler: (m: SyncMessage) => void) {
  const ref = useRef(handler);
  ref.current = handler;
  useEffect(() => {
    if (!channel) return;
    const listener = (e: MessageEvent<SyncMessage>) => ref.current(e.data);
    channel.addEventListener("message", listener);
    return () => channel.removeEventListener("message", listener);
  }, []);
}

export const MAP_PATH = `${import.meta.env.BASE_URL}map`;
export const isMapWindow = () => location.pathname.replace(/\/$/, "").endsWith("/map");

export const DASHBOARD_PATH = `${import.meta.env.BASE_URL}dashboard`;
export const CALL_CENTER_PATH = import.meta.env.BASE_URL;
export const isDashboardWindow = () => location.pathname.replace(/\/$/, "").endsWith("/dashboard");

export const RIDES_PATH = `${import.meta.env.BASE_URL}rides`;
export const isRidesWindow = () => location.pathname.replace(/\/$/, "").endsWith("/rides");

export const STATEMENTS_PATH = `${import.meta.env.BASE_URL}statements`;
export const isStatementsWindow = () => location.pathname.replace(/\/$/, "").endsWith("/statements");

export const ADMIN_PATH = `${import.meta.env.BASE_URL}admin`;
export const isAdminWindow = () => location.pathname.replace(/\/$/, "").endsWith("/admin");

/** Opens the admin page in its own tab (dispatch keeps running), or brings it forward. */
export function openAdmin() {
  window.open(ADMIN_PATH, "taxi-dispatch-admin")?.focus();
}

/** Opens the map window, or brings it forward if it is already open (same window name). */
export function openMapWindow() {
  const w = window.open(MAP_PATH, "taxi-dispatch-map", "popup,width=1400,height=900");
  w?.focus();
}

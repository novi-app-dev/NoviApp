// Live push from the API (SignalR hub /api/hubs/dispatch). One connection per window, started while logged in.
// Ride / car changes refresh the matching queries at once; polling continues slowly as a fallback (hooks.ts).
import { useEffect, useSyncExternalStore } from "react";
import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from "@microsoft/signalr";
import type { QueryClient } from "@tanstack/react-query";
import { auth } from "./client";
import { isPartner } from "../partnerRoles";
import type { CallerInfo, DriverMessage, RideOfferEvent, RideRating } from "./types";

/** An incoming / answered call as pushed by the API (CallsController). */
export type LiveCall = { callId: number; caller: CallerInfo };

export type CallEvent =
  | { type: "incoming"; call: LiveCall }
  | { type: "answered"; call: LiveCall }
  | { type: "taken"; callId: number; userId: number }
  | { type: "ended"; callId: number };

let connection: HubConnection | null = null;
let connected = false;
let queryClient: QueryClient | null = null;
const statusListeners = new Set<() => void>();
const callListeners = new Set<(e: CallEvent) => void>();
const messageListeners = new Set<(m: DriverMessage) => void>();
const offerListeners = new Set<(e: RideOfferEvent) => void>();
const ratingListeners = new Set<(r: RideRating) => void>();

function setConnected(value: boolean) {
  if (value === connected) return;
  connected = value;
  statusListeners.forEach(l => l());
}

async function start() {
  // partners have no live push (the hub is for staff): their portal polls
  if (connection || !auth.token || isPartner()) return;
  const c = new HubConnectionBuilder()
    .withUrl("/api/hubs/dispatch", { accessTokenFactory: () => auth.fresh() })
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: ctx => Math.min(30000, 1000 * 2 ** Math.min(ctx.previousRetryCount, 5)) })
    .configureLogging(LogLevel.Warning)
    .build();
  connection = c;

  c.on("rideChanged", () => {
    queryClient?.invalidateQueries({ queryKey: ["rides"] });
    queryClient?.invalidateQueries({ queryKey: ["nearest"] });
  });
  c.on("unitsChanged", () => {
    queryClient?.invalidateQueries({ queryKey: ["units"] });
  });
  // driver messages: a new one (message) or read marks (null)
  c.on("messagesChanged", (_driverId: number, message: DriverMessage | null) => {
    queryClient?.invalidateQueries({ queryKey: ["messages"] });
    if (message) messageListeners.forEach(l => l(message));
  });
  // a driver accepted / declined an offered ride in the app, or let it time out (the ride itself comes via rideChanged)
  c.on("rideOfferAnswered", (e: RideOfferEvent) => offerListeners.forEach(l => l(e)));
  // a customer gave a ride 1–2 stars
  c.on("rideRated", (r: RideRating) => {
    queryClient?.invalidateQueries({ queryKey: ["ratings"] });
    ratingListeners.forEach(l => l(r));
  });
  c.on("incomingCall",(call: LiveCall) => callListeners.forEach(l => l({ type: "incoming", call })));
  c.on("callAnswered", (call: LiveCall) => callListeners.forEach(l => l({ type: "answered", call })));
  c.on("callTaken", (callId: number, userId: number) => callListeners.forEach(l => l({ type: "taken", callId, userId })));
  c.on("callEnded", (callId: number) => callListeners.forEach(l => l({ type: "ended", callId })));
  c.onreconnecting(() => setConnected(false));
  c.onreconnected(() => {
    setConnected(true);
    // events may have been missed while away
    queryClient?.invalidateQueries();
  });
  c.onclose(() => {
    setConnected(false);
    // automatic reconnect gave up (or the API was down at start): try again later while still logged in
    if (connection === c) {
      connection = null;
      setTimeout(() => void start(), 30000);
    }
  });

  try {
    await c.start();
    setConnected(c.state === HubConnectionState.Connected);
  } catch {
    if (connection === c) {
      connection = null;
      setTimeout(() => void start(), 15000);
    }
  }
}

async function stop() {
  const c = connection;
  connection = null;
  setConnected(false);
  await c?.stop().catch(() => undefined);
}

auth.subscribe(() => {
  // new login (or logout): reconnect with the new token
  void stop().then(() => { if (auth.token) void start(); });
});

/** Starts the live connection for this window; call once near the root with the app's QueryClient. */
export function useLive(qc: QueryClient) {
  useEffect(() => {
    queryClient = qc;
    void start();
  }, [qc]);
}

/** True while the push connection is up (polling then slows down). */
export const useLiveConnected = () =>
  useSyncExternalStore(l => { statusListeners.add(l); return () => { statusListeners.delete(l); }; }, () => connected);

/** Incoming / answered / ended calls (call center only). */
export function useCallEvents(handler: (e: CallEvent) => void) {
  useEffect(() => {
    callListeners.add(handler);
    return () => { callListeners.delete(handler); };
  }, [handler]);
}

/** Drivers' answers to offered rides (call center: toast for declines / no answer). */
export function useOfferEvents(handler: (e: RideOfferEvent) => void) {
  useEffect(() => {
    offerListeners.add(handler);
    return () => { offerListeners.delete(handler); };
  }, [handler]);
}

/** Low ride ratings (1–2 stars) as customers give them (call center: alert for supervisors). */
export function useRatingEvents(handler: (r: RideRating) => void) {
  useEffect(() => {
    ratingListeners.add(handler);
    return () => { ratingListeners.delete(handler); };
  }, [handler]);
}

/** New driver messages as they are pushed (both directions; the messages panel shows a toast for drivers' ones). */
export function useMessageEvents(handler: (m: DriverMessage) => void) {
  useEffect(() => {
    messageListeners.add(handler);
    return () => { messageListeners.delete(handler); };
  }, [handler]);
}

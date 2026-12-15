import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from "@microsoft/signalr";
import { QueryClient } from "@tanstack/react-query";
import { session } from "./api";

// Live push from /api/hubs/driver: a new offer, an offer closed, a ride changed by dispatch, a message, shift ended
// by dispatch. Each event refreshes the matching data; the screens also poll as a fallback.

export const queryClient = new QueryClient({
  defaultOptions: { queries: { retry: 1, staleTime: 2000, refetchOnWindowFocus: false } },
});

let connection: HubConnection | null = null;
const stateListeners = new Set<(live: boolean) => void>();
const offerListeners = new Set<() => void>();

export const onLiveState = (f: (live: boolean) => void) => { stateListeners.add(f); return () => { stateListeners.delete(f); }; };
/** A new offer arrived (the home screen plays the sound). */
export const onOffer = (f: () => void) => { offerListeners.add(f); return () => { offerListeners.delete(f); }; };

const setLive = (live: boolean) => stateListeners.forEach(f => f(live));

export function isLive() { return connection?.state === HubConnectionState.Connected; }

export async function connectLive() {
  if (connection) return;
  const c = new HubConnectionBuilder()
    .withUrl(`${session.server}/api/hubs/driver`, { accessTokenFactory: () => session.token })
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: ctx => Math.min(30000, 1000 * 2 ** Math.min(ctx.previousRetryCount, 5)) })
    .configureLogging(LogLevel.None)
    .build();
  connection = c;
  c.on("offer", () => { queryClient.invalidateQueries({ queryKey: ["offers"] }); offerListeners.forEach(f => f()); });
  c.on("offerClosed", () => { queryClient.invalidateQueries({ queryKey: ["offers"] }); queryClient.invalidateQueries({ queryKey: ["rides"] }); });
  c.on("ride", () => { queryClient.invalidateQueries({ queryKey: ["rides"] }); });
  c.on("message", () => { queryClient.invalidateQueries({ queryKey: ["messages"] }); });
  c.on("shiftEnded", () => { queryClient.invalidateQueries({ queryKey: ["shift"] }); });
  c.onreconnecting(() => setLive(false));
  c.onreconnected(() => { setLive(true); queryClient.invalidateQueries(); });
  c.onclose(() => { setLive(false); if (connection === c) { connection = null; setTimeout(() => { if (session.token) connectLive(); }, 5000); } });
  try {
    await c.start();
    setLive(true);
  } catch {
    connection = null;
    setLive(false);
    setTimeout(() => { if (session.token) connectLive(); }, 5000);
  }
}

export async function disconnectLive() {
  const c = connection;
  connection = null;
  setLive(false);
  if (c) await c.stop().catch(() => {});
}

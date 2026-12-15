import * as SecureStore from "expo-secure-store";

// ---- session (kept in the phone's secure storage; the background GPS task reads it too) ----

const KEYS = { server: "taxi.server", token: "taxi.token", lang: "taxi.lang", nav: "taxi.nav" } as const;

export const session = { server: "", token: "", lang: "sl", nav: "" as "" | "google" | "waze" };

export async function loadSession(): Promise<typeof session> {
  const [server, token, lang, nav] = await Promise.all(
    [KEYS.server, KEYS.token, KEYS.lang, KEYS.nav].map(k => SecureStore.getItemAsync(k)));
  session.server = server ?? "";
  session.token = token ?? "";
  session.lang = lang ?? "sl";
  session.nav = (nav as typeof session.nav) ?? "";
  return session;
}

export async function saveSession(changes: Partial<typeof session>) {
  Object.assign(session, changes);
  for (const [key, value] of Object.entries(changes)) {
    const storeKey = KEYS[key as keyof typeof KEYS];
    if (value) await SecureStore.setItemAsync(storeKey, String(value));
    else await SecureStore.deleteItemAsync(storeKey);
  }
}

/** "http://192.168.1.20:8080" from what the driver typed ("192.168.1.20:8080", trailing slash…). */
export function cleanServer(text: string): string {
  let s = text.trim().replace(/\/+$/, "");
  if (s && !/^https?:\/\//i.test(s)) s = "http://" + s;
  return s;
}

// ---- calls ----

export class ApiError extends Error {
  constructor(public status: number, message: string) { super(message); }
}

/** Called on a 401 (token expired or the driver was deactivated): back to the login screen. */
export let onUnauthorized = () => {};
export function setUnauthorizedHandler(f: () => void) { onUnauthorized = f; }

export async function api<T>(path: string, init: { method?: string; body?: unknown } = {}): Promise<T> {
  if (!session.server) throw new ApiError(0, "No server address");
  let res: Response;
  try {
    res = await fetch(session.server + path, {
      method: init.method ?? (init.body === undefined ? "GET" : "POST"),
      headers: {
        Accept: "application/json",
        "Accept-Language": session.lang,
        ...(init.body !== undefined ? { "Content-Type": "application/json" } : {}),
        ...(session.token ? { Authorization: `Bearer ${session.token}` } : {}),
      },
      body: init.body === undefined ? undefined : JSON.stringify(init.body),
    });
  } catch {
    throw new ApiError(0, "No connection to the server");
  }
  if (res.status === 401 && session.token && !path.endsWith("/login")) onUnauthorized();
  if (!res.ok) {
    let title = res.statusText || `HTTP ${res.status}`;
    try {
      const p = await res.json();
      title = p.title ?? title;
      if (p.errors) title = Object.values(p.errors as Record<string, string[]>).flat().join(" ") || title;
    } catch { /* not JSON */ }
    throw new ApiError(res.status, title);
  }
  if (res.status === 204) return undefined as T;
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

/** POST without waiting for a body (heartbeat, pause …). */
export const post = <T = void>(path: string, body: unknown = {}) => api<T>(path, { method: "POST", body });

// ---- types (as the API sends them) ----

export interface Me { id: number; name: string; surname: string; driverNumber: string | null; vehicle: string | null; active: boolean }

export interface Shift {
  id: number; vehicleId: number; vehicle: string | null; startedAt: string; pauseStartedAt: string | null; pauseSeconds: number;
  endedAt: string | null; ridesOffered: number | null; ridesAccepted: number | null; ridesCompleted: number | null;
  streetPickups: number | null; earned: number | null; cash: number | null; card: number | null; invoice: number | null;
}

export interface Stop { address: string; lat: number | null; lng: number | null }

export interface Offer {
  id: number; rideId: number; offeredAt: string; expiresAt: string | null; answer: string | null; vehicle: string | null;
  pickupAddress: string; pickupLat: number | null; pickupLng: number | null;
  destinationAddress: string | null; destinationLat: number | null; destinationLng: number | null; stops: Stop[];
  pickupAt: string | null; passengers: number; passengerName: string | null; note: string | null; paymentType: string | null;
  estimatedPriceMin: number | null; estimatedPriceMax: number | null; routeDistanceKm: number | null; routeDurationMin: number | null;
  specialRequests: string[];
}

export type RideStatus = "Ordered" | "Assigning" | "Assigned" | "PickedUp" | "Completed" | "Cancelled" | "NoShow" | "Deleted";

export interface Ride {
  id: number; status: RideStatus; source: string; pickupAddress: string; pickupLat: number | null; pickupLng: number | null;
  stops: Stop[]; destinationAddress: string | null; destinationLat: number | null; destinationLng: number | null;
  pickupAt: string | null; passengers: number; passengerName: string | null; passengerPhone: string | null; note: string | null;
  paymentType: string | null; paymentCode: string | null; company: string | null; companyInvoice: boolean;
  estimatedPriceMin: number | null; estimatedPriceMax: number | null; routeDistanceKm: number | null; routeDurationMin: number | null;
  specialRequests: string[]; vehicle: string | null; assignedAt: string | null; arrivedAt: string | null; pickedUpAt: string | null;
  completedAt: string | null; finalPrice: number | null; commissionAmount: number | null;
}

export interface RideLine {
  id: number; status: RideStatus; at: string; pickup: string | null; destination: string | null; price: number | null;
  paymentCode: string | null; paymentType: string | null; commissionAmount: number | null; source: string;
}

export interface Earnings {
  rides: number; earned: number; cash: number; card: number; invoice: number; commission: number; monthlyPayment: boolean;
  noShows: number; days: { day: string; rides: number; earned: number }[];
}

export interface Rating { average: number | null; count: number; recent: { stars: number; comment: string | null; createdAt: string }[] }

export interface StandPlace { standId: number; stand: string; position: number; cars: number }
export interface StandCar { position: number; car: string; driver: string | null; driverNumber: string | null; waitingMin: number; mine: boolean; stand?: string | null }
export interface BusyCar { car: string; driver: string | null; driverNumber: string | null; status: "ToCustomer" | "WithCustomer"; mine: boolean }
export interface StandQueue { standId: number; title: string; cars: StandCar[]; busy?: BusyCar[] | null; center?: { lat: number; lng: number } | null }

export interface Message {
  id: number; direction: "ToDriver" | "FromDriver"; text: string; sentAt: string; sentBy: string | null; readAt: string | null;
  rideId: number | null; broadcastId: number | null;
}

export interface PaymentType { id: number; code: string; name: string }

export interface Place { displayName: string; lat: number; lng: number; category: string | null; type: string | null }

export interface Route { distanceKm: number; durationMin: number; shape: [number, number][] | null }

/** Heat map of busy areas: hexagon centres with level 1 warm, 2 hot, 3 very hot (GET /api/driver/heatmap). */
export interface HeatMap { cellMeters: number; refLat: number; cells: { lat: number; lng: number; level: number }[]; at: string }


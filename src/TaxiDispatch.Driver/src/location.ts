import * as Location from "expo-location";
import * as Notifications from "expo-notifications";
import * as TaskManager from "expo-task-manager";
import { AppState, Platform } from "react-native";
import { api, loadSession, post, session, type Offer } from "./api";
import { t } from "./i18n";

// While a shift runs the phone reports its position every ~5 s (also with the screen off: Android foreground service
// "You are online"). Each report is the heartbeat that keeps the shift alive and puts the car on the dispatcher's map.
// The same task checks for new offers when the app is in the background and shows a loud notification.

export const LOCATION_TASK = "taxi-location";
export const OFFER_CHANNEL = "offers";

/** Last known position, for the map and the street ride. */
export let lastPosition: { lat: number; lng: number; heading: number | null; at: number } | null = null;
const listeners = new Set<(p: NonNullable<typeof lastPosition>) => void>();
export function onPosition(f: (p: NonNullable<typeof lastPosition>) => void) {
  listeners.add(f);
  return () => { listeners.delete(f); };
}

const notified = new Set<number>();

async function report(loc: Location.LocationObject) {
  const heading = loc.coords.heading != null && loc.coords.heading >= 0 ? Math.round(loc.coords.heading) % 360 : null;
  lastPosition = { lat: loc.coords.latitude, lng: loc.coords.longitude, heading, at: loc.timestamp };
  listeners.forEach(f => f(lastPosition!));
  if (!session.token) await loadSession(); // the task can run before the app's screens (headless start)
  if (!session.token || !session.server) return;
  try {
    await post("/api/driver/heartbeat", {
      lat: Number(loc.coords.latitude.toFixed(6)), lng: Number(loc.coords.longitude.toFixed(6)), heading,
    });
  } catch { /* offline for a moment: the next report tries again */ }
  if (AppState.currentState !== "active") {
    try {
      for (const o of await api<Offer[]>("/api/driver/offers")) {
        if (notified.has(o.id)) continue;
        notified.add(o.id);
        await Notifications.scheduleNotificationAsync({
          content: { title: t("New ride offer"), body: `${o.pickupAddress}\n${t("Open the app to accept")}`, sound: "offer.wav",
            data: { offerId: o.id } },
          trigger: null,
        });
      }
    } catch { /* next round */ }
  }
}

// must be defined at the top level of the bundle (imported first in app/_layout.tsx)
TaskManager.defineTask<{ locations: Location.LocationObject[] }>(LOCATION_TASK, async ({ data, error }) => {
  if (error || !data?.locations?.length) return;
  await report(data.locations[data.locations.length - 1]);
});

/** Android channel for offers: loud, heads-up, our sound (created before asking for the notification permission). */
export async function setUpNotifications() {
  if (Platform.OS === "android") {
    await Notifications.setNotificationChannelAsync(OFFER_CHANNEL, {
      name: "Ride offers", importance: Notifications.AndroidImportance.MAX, sound: "offer.wav",
      vibrationPattern: [0, 500, 300, 500, 300, 500], lockscreenVisibility: Notifications.AndroidNotificationVisibility.PUBLIC,
    });
  }
  await Notifications.requestPermissionsAsync();
}

/** Asks for the location permissions; false when the driver refused the foreground one. */
export async function askLocation(): Promise<{ ok: boolean; background: boolean }> {
  const fg = await Location.requestForegroundPermissionsAsync();
  if (fg.status !== "granted") return { ok: false, background: false };
  const bg = await Location.requestBackgroundPermissionsAsync().catch(() => ({ status: "denied" }));
  return { ok: true, background: bg.status === "granted" };
}

/** Starts the position reports (idempotent). */
export async function startTracking() {
  if (await Location.hasStartedLocationUpdatesAsync(LOCATION_TASK).catch(() => false)) return;
  await Location.startLocationUpdatesAsync(LOCATION_TASK, {
    accuracy: Location.Accuracy.High,
    timeInterval: 5000,
    distanceInterval: 0, // also when standing at a stand: the heartbeat keeps the car on the map
    showsBackgroundLocationIndicator: true,
    pausesUpdatesAutomatically: false,
    foregroundService: {
      notificationTitle: t("You are online"),
      notificationBody: t("Waiting for rides"),
      notificationColor: "#1f2937",
      killServiceOnDestroy: false,
    },
  });
  // a first position at once (the task's first report can take a few seconds)
  Location.getCurrentPositionAsync({ accuracy: Location.Accuracy.High }).then(report).catch(() => {});
}

export async function stopTracking() {
  if (await Location.hasStartedLocationUpdatesAsync(LOCATION_TASK).catch(() => false))
    await Location.stopLocationUpdatesAsync(LOCATION_TASK);
}

import * as SecureStore from "expo-secure-store";
import { useSyncExternalStore } from "react";
import { setPalette, type ThemeName } from "./components/ui";

// Colour theme of the driver app (user's choices): the driver's own pick (menu, kept on the phone), else the
// installation's default from the admin "Appearance" page (GET /api/driver/settings → theme), else light.

const OWN = "taxi.theme";
const INSTALLATION = "taxi.theme.installation";
const NAMES: ThemeName[] = ["light", "dark", "taxi", "contrast"];
const valid = (v: unknown): ThemeName | null => (NAMES as unknown[]).includes(v) ? v as ThemeName : null;

let own: ThemeName | null = null;
let installation: ThemeName | null = null;
let version = 0;
const listeners = new Set<() => void>();

export const effectiveTheme = (): ThemeName => own ?? installation ?? "light";
export const ownTheme = () => own;
export const installationTheme = (): ThemeName => installation ?? "light";

function apply() {
  setPalette(effectiveTheme());
  version++;
  listeners.forEach(f => f());
}

/** Before the first screen: the last known choice from the phone. */
export async function loadTheme() {
  own = valid(await SecureStore.getItemAsync(OWN).catch(() => null));
  installation = valid(await SecureStore.getItemAsync(INSTALLATION).catch(() => null));
  apply();
}

/** The driver picked a theme in the menu (null = the installation's default). */
export async function setOwnTheme(theme: ThemeName | null) {
  own = theme;
  if (theme) await SecureStore.setItemAsync(OWN, theme); else await SecureStore.deleteItemAsync(OWN);
  apply();
}

/** The installation's default arrived with the app settings: remembered, and shown unless the driver picked one. */
export async function rememberInstallationTheme(theme: unknown) {
  const v = valid(theme);
  if (!v || v === installation) return;
  installation = v;
  await SecureStore.setItemAsync(INSTALLATION, v).catch(() => {});
  if (!own) apply();
}

/** Changes whenever the colours do (the layout re-mounts the screens with it). */
export function useThemeVersion() {
  return useSyncExternalStore(f => { listeners.add(f); return () => { listeners.delete(f); }; }, () => version);
}

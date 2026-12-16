import { t } from "./i18n";

/**
 * Colour themes (user's choices): every user picks one (saved on the account, PUT /api/auth/theme), users who picked none
 * get the installation's default (admin "Appearance", GET /api/branding). The colours themselves are CSS variables in
 * styles.css under :root[data-theme="…"].
 */
export type Theme = "light" | "dark" | "taxi" | "contrast";

/** Theme names in the user's language (a function: the language is loaded after this module). */
export const themeOptions = (): [Theme, string][] => [
  ["light", t("Light")],
  ["dark", t("Dark")],
  ["taxi", t("Taxi yellow")],
  ["contrast", t("High contrast")],
];

export const isTheme = (v: unknown): v is Theme => v === "light" || v === "dark" || v === "taxi" || v === "contrast";

/** The user's own pick ("" = follow the default) and the installation's default + logo version, kept between visits. */
const USER_KEY = "taxi.theme";
const DEFAULT_KEY = "taxi.theme.default";
const LOGO_KEY = "taxi.logo.version";
const NAME_KEY = "taxi.app.name";
/** Which own logos are uploaded: "1" = yes (normal / dark-background logo). */
const OWN_KEY = "taxi.logo.own";
const OWN_DARK_KEY = "taxi.logo.dark";

/** The installation's name (admin Appearance): headers, login, browser tab. */
export const appName = () => read(NAME_KEY) || "TaxiDispatch";

function read(key: string): string | null {
  try { return localStorage.getItem(key); } catch { return null; }
}
function write(key: string, value: string | null) {
  try { value === null ? localStorage.removeItem(key) : localStorage.setItem(key, value); } catch { /* storage blocked */ }
}

/** Which theme shows: the user's pick, else the installation's default, else light. */
export function effectiveTheme(user: string | null, installation: string | null): Theme {
  return isTheme(user) ? user : isTheme(installation) ? installation : "light";
}

export const userTheme = (): Theme | null => { const v = read(USER_KEY); return isTheme(v) ? v : null; };
export const defaultTheme = (): Theme => { const v = read(DEFAULT_KEY); return isTheme(v) ? v : "light"; };

const listeners = new Set<() => void>();
/** Re-render on a theme / logo change (useTheme in components). */
export function onThemeChange(f: () => void) { listeners.add(f); return () => { listeners.delete(f); }; }

function apply() {
  document.documentElement.dataset.theme = effectiveTheme(userTheme(), defaultTheme());
  document.title = appName();
  listeners.forEach(f => f());
}

/**
 * Where a logo sits: "header" (dark in the dark theme and in the taxi theme's black header) or "page" (dark only in the
 * dark theme). On a dark background the dark-background logo is used when one is uploaded.
 */
export type LogoPlace = "header" | "page";

export function isDarkBackground(theme: Theme, place: LogoPlace): boolean {
  return theme === "dark" || (place === "header" && theme === "taxi");
}

const onDark = (place: LogoPlace) => isDarkBackground(effectiveTheme(userTheme(), defaultTheme()), place);

/** An own logo shows here (then it stands alone, without the name next to it). */
export const hasOwnLogo = (place: LogoPlace = "header") =>
  read(OWN_KEY) === "1" || (onDark(place) && read(OWN_DARK_KEY) === "1");

/** The logo URL for that place; the version makes the browser fetch a replaced logo at once. */
export const logoUrl = (place?: LogoPlace) => logoSrc(!!place && onDark(place));

/** The logo for a light (false) or dark (true) background. */
export const logoSrc = (dark: boolean) =>
  `/api/branding/logo?v=${encodeURIComponent(read(LOGO_KEY) ?? "default")}${dark ? "&dark=true" : ""}`;

/**
 * At start (before the first render, so there is no flash): last known theme at once, then the installation's current
 * default + logo from the API. The other window's changes arrive through the storage event.
 */
export function initTheme() {
  apply();
  setFavicon();
  window.addEventListener("storage", e => { if (e.key && [USER_KEY, DEFAULT_KEY, LOGO_KEY, NAME_KEY, OWN_KEY, OWN_DARK_KEY].includes(e.key)) { setFavicon(); apply(); } });
  void refreshBranding();
}

export async function refreshBranding() {
  try {
    const res = await fetch("/api/branding");
    if (!res.ok) return;
    const b = await res.json() as { defaultTheme: string; logoVersion: string; name?: string; hasLogo?: boolean; hasDarkLogo?: boolean };
    write(DEFAULT_KEY, isTheme(b.defaultTheme) ? b.defaultTheme : null);
    write(LOGO_KEY, b.logoVersion);
    write(NAME_KEY, b.name || null);
    write(OWN_KEY, b.hasLogo ? "1" : null);
    write(OWN_DARK_KEY, b.hasDarkLogo ? "1" : null);
    setFavicon();
    apply();
  } catch { /* API down: keep the last known look */ }
}

/** The user's theme from their account (login answer): null = follow the default. */
export function rememberUserTheme(theme: string | null | undefined) {
  write(USER_KEY, isTheme(theme) ? theme : null);
  apply();
}

function setFavicon() {
  let link = document.querySelector<HTMLLinkElement>("link[rel='icon']");
  if (!link) { link = document.createElement("link"); link.rel = "icon"; document.head.appendChild(link); }
  link.href = logoUrl();
}

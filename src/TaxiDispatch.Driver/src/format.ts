// Pure helpers (no React Native imports): tested with `npm test` (node --test).

/** "24,50 €" (sl / de / sr) or "€24.50" (en). */
export function money(value: number | null | undefined, lang: string): string {
  if (value == null || Number.isNaN(value)) return "–";
  const fixed = Math.abs(value).toFixed(2);
  const sign = value < 0 ? "-" : "";
  if (lang === "en") return `${sign}€${fixed}`;
  const [whole, cents] = fixed.split(".");
  const grouped = whole.replace(/\B(?=(\d{3})+(?!\d))/g, ".");
  return `${sign}${grouped},${cents} €`;
}

/** Info price "12,00–15,50 €" or one value when both are the same; null when there is none. */
export function priceRange(min: number | null | undefined, max: number | null | undefined, lang: string): string | null {
  if (min == null && max == null) return null;
  if (min == null || max == null || min === max) return money(min ?? max, lang);
  return `${money(min, lang).replace(" €", "").replace("€", "")}–${money(max, lang)}`;
}

/** Whole seconds until the offer expires (0 when past); null = the offer has no timeout. */
export function secondsLeft(expiresAt: string | null | undefined, now: number): number | null {
  if (!expiresAt) return null;
  return Math.max(0, Math.ceil((Date.parse(expiresAt) - now) / 1000));
}

/** Countdown ring fill 1 → 0 between the offer time and its expiry. */
export function countdownFraction(offeredAt: string, expiresAt: string | null | undefined, now: number): number {
  if (!expiresAt) return 1;
  const total = Date.parse(expiresAt) - Date.parse(offeredAt);
  if (total <= 0) return 0;
  return Math.min(1, Math.max(0, (Date.parse(expiresAt) - now) / total));
}

/** "m:ss" for a waiting timer. */
export function clock(seconds: number): string {
  const s = Math.max(0, Math.floor(seconds));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}`;
}

/** The no-show button unlocks this long after Arrived (API rule: 5 min). */
export const NO_SHOW_WAIT_SECONDS = 5 * 60;

export function noShowAllowed(arrivedAt: string | null | undefined, now: number): boolean {
  return !!arrivedAt && now - Date.parse(arrivedAt) >= NO_SHOW_WAIT_SECONDS * 1000;
}

/** Local calendar day as yyyy-MM-dd (what the API's from / to expect). */
export function isoDay(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
}

export type Period = "today" | "week" | "month";

/** from..to (local days) for the earnings tabs: today, this week (Monday on), this month. */
export function periodRange(period: Period, today: Date): { from: string; to: string } {
  const to = isoDay(today);
  if (period === "today") return { from: to, to };
  if (period === "month") return { from: isoDay(new Date(today.getFullYear(), today.getMonth(), 1)), to };
  const back = (today.getDay() + 6) % 7; // Monday = 0
  return { from: isoDay(new Date(today.getFullYear(), today.getMonth(), today.getDate() - back)), to };
}

/** The typed taximeter amount: "24,5" / "24.50" → 24.5; null when it isn't a price. */
export function parsePrice(text: string): number | null {
  const clean = text.trim().replace(/\s|€/g, "").replace(",", ".");
  if (!/^\d{1,6}(\.\d{0,2})?$/.test(clean)) return null;
  const value = Number(clean);
  return Number.isFinite(value) ? value : null;
}

/** "lat,lng;lat,lng" for /api/driver/route; points without a position are skipped. */
export function routePoints(points: ({ lat: number | null | undefined; lng: number | null | undefined } | null | undefined)[]): string | null {
  const ok = points.filter((p): p is { lat: number; lng: number } => p != null && p.lat != null && p.lng != null);
  return ok.length >= 2 ? ok.map(p => `${p.lat.toFixed(6)},${p.lng.toFixed(6)}`).join(";") : null;
}

/**
 * Map names are long ("Sitarjevška cesta 16, Zagorica, Litija, Upravna enota Litija, 1270, Slovenija"): street and
 * number, town. Saved places (POI) keep their full title.
 */
export function shortPlace(name: string, keep = false): string {
  if (keep) return name;
  const parts = name.split(",").map(p => p.trim()).filter(Boolean);
  if (parts.length <= 2) return parts.join(", ");
  // "16, Sitarjevška cesta, …" (number first) → "Sitarjevška cesta 16"
  const head = /^\d+[a-z]?$/i.test(parts[0]) ? `${parts[1]} ${parts[0]}` : parts[0];
  const rest = /^\d+[a-z]?$/i.test(parts[0]) ? parts.slice(2) : parts.slice(1);
  const town = rest.find(p => !/^\d{4}$/.test(p) && !/^(Upravna enota|Občina|Mestna občina|Slovenija)/i.test(p));
  return town && town !== head ? `${head}, ${town}` : head;
}

/** Navigation app links (https: open the app when installed, else the browser). */
export function navigationUrl(app: "google" | "waze", lat: number, lng: number): string {
  return app === "waze"
    ? `https://waze.com/ul?ll=${lat},${lng}&navigate=yes`
    : `https://www.google.com/maps/dir/?api=1&destination=${lat},${lng}&travelmode=driving`;
}

/** Air (great-circle) distance in km between two points. */
export function airKm(a: { lat: number; lng: number }, b: { lat: number; lng: number }): number {
  const rad = Math.PI / 180;
  const dLat = (b.lat - a.lat) * rad, dLng = (b.lng - a.lng) * rad;
  const h = Math.sin(dLat / 2) ** 2 + Math.cos(a.lat * rad) * Math.cos(b.lat * rad) * Math.sin(dLng / 2) ** 2;
  return 12742 * Math.asin(Math.min(1, Math.sqrt(h)));
}

/** "850 m" under 1 km, else "2,3 km" (one decimal; "12 km" from 10 km). */
export function kmText(km: number, lang: string): string {
  if (km < 1) return `${Math.round(km * 1000 / 50) * 50} m`;
  const v = km < 10 ? km.toFixed(1) : Math.round(km).toString();
  return `${lang === "en" ? v : v.replace(".", ",")} km`;
}

/** Areas nearest first (by their centre; areas without one last), keeping the given order for ties. */
export function byDistance<T extends { center?: { lat: number; lng: number } | null }>(items: T[], from: { lat: number; lng: number }): T[] {
  const d = (x: T) => x.center ? airKm(from, x.center) : Infinity;
  return items.map((x, i) => [x, d(x), i] as const).sort((a, b) => a[1] - b[1] || a[2] - b[2]).map(x => x[0]);
}

/**
 * Corners of a heat map hexagon from its centre (pointy-top, same flat projection as the API's HexGrid:
 * x = lng · cos(refLat) · 111 320 m, y = lat · 110 574 m); cellMeters = width across the flat sides.
 */
export function hexCorners(lat: number, lng: number, cellMeters: number, refLat: number): [number, number][] {
  const perLat = 110574, perLng = 111320 * Math.cos(refLat * Math.PI / 180), size = cellMeters / Math.sqrt(3);
  const cx = lng * perLng, cy = lat * perLat;
  return [0, 1, 2, 3, 4, 5].map(i => {
    const a = (60 * i - 30) * Math.PI / 180;
    return [(cy + size * Math.sin(a)) / perLat, (cx + size * Math.cos(a)) / perLng];
  });
}


// Car route helpers for the map window's route view (pure, tested in route.test.ts).
import type { UnitStatusName } from "./api/types";

/** One saved position (GET /api/units/route). */
export interface RoutePoint { at: string; lat: number; lng: number; status: number; heading: number }

export interface RouteStop { from: string; to: string; minutes: number; lat: number; lng: number }

export interface RouteStats { km: number; stops: RouteStop[]; from: string | null; to: string | null }

/** A car standing within this many metres... */
export const STOP_RADIUS_M = 50;
/** ...for at least this many minutes is a stop. */
export const STOP_MINUTES = 5;

/** Feed status number → the status names used for colours (same as the live map). */
export function statusName(s: number): UnitStatusName {
  if (s < 0) return "offline";
  return (["free", "assigning", "to_customer", "with_customer"] as const)[s] ?? "unknown";
}

/** Distance in metres between two points (haversine). */
export function metres(a: { lat: number; lng: number }, b: { lat: number; lng: number }): number {
  const r = 6371000, rad = Math.PI / 180;
  const dLat = (b.lat - a.lat) * rad, dLng = (b.lng - a.lng) * rad;
  const h = Math.sin(dLat / 2) ** 2 + Math.cos(a.lat * rad) * Math.cos(b.lat * rad) * Math.sin(dLng / 2) ** 2;
  return 2 * r * Math.asin(Math.min(1, Math.sqrt(h)));
}

const ms = (iso: string) => new Date(iso).getTime();

/** Distance driven, stops (≥ STOP_MINUTES within STOP_RADIUS_M of where the car stopped) and first / last time. */
export function routeStats(points: RoutePoint[]): RouteStats {
  let km = 0;
  for (let i = 1; i < points.length; i++) km += metres(points[i - 1], points[i]) / 1000;

  const stops: RouteStop[] = [];
  let i = 0;
  while (i < points.length) {
    let j = i;
    while (j + 1 < points.length && metres(points[i], points[j + 1]) <= STOP_RADIUS_M) j++;
    const minutes = (ms(points[j].at) - ms(points[i].at)) / 60000;
    if (j > i && minutes >= STOP_MINUTES) {
      stops.push({ from: points[i].at, to: points[j].at, minutes: Math.round(minutes), lat: points[i].lat, lng: points[i].lng });
      i = j + 1;
    } else i++;
  }
  return { km: Math.round(km * 10) / 10, stops, from: points[0]?.at ?? null, to: points.at(-1)?.at ?? null };
}

/** The route split where the status changes; neighbouring pieces share their joining point so the line has no gaps. */
export function statusSegments(points: RoutePoint[]): { status: UnitStatusName; path: [number, number][] }[] {
  const out: { status: UnitStatusName; path: [number, number][] }[] = [];
  for (let i = 0; i < points.length; i++) {
    const p = points[i], status = statusName(p.status), ll: [number, number] = [p.lat, p.lng];
    const last = out.at(-1);
    if (last && last.status === status) last.path.push(ll);
    else {
      if (last) last.path.push(ll);   // close the previous piece at this point
      out.push({ status, path: [ll] });
    }
  }
  return out.filter(s => s.path.length > 1);
}

/** Where the car was at a moment: between the two saved points around it (straight line, by time). */
export function positionAt(points: RoutePoint[], t: number): { lat: number; lng: number; status: number; at: number } | null {
  if (points.length === 0) return null;
  if (t <= ms(points[0].at)) return { ...points[0], at: ms(points[0].at) };
  for (let i = 1; i < points.length; i++) {
    const a = points[i - 1], b = points[i], ta = ms(a.at), tb = ms(b.at);
    if (t <= tb) {
      const f = tb === ta ? 1 : (t - ta) / (tb - ta);
      return { lat: a.lat + (b.lat - a.lat) * f, lng: a.lng + (b.lng - a.lng) * f, status: a.status, at: t };
    }
  }
  const last = points[points.length - 1];
  return { ...last, at: ms(last.at) };
}

import { useEffect, useMemo, useState, type FormEvent } from "react";
import L from "leaflet";
import { Marker, Polyline, Tooltip, useMap } from "react-leaflet";
import { useQuery } from "@tanstack/react-query";
import { api, q } from "../api/client";
import { positionAt, routeStats, statusName, statusSegments, type RoutePoint } from "../route";
import { UNIT_STATUSES } from "../format";
import { t, locale } from "../i18n";

/** What the route view shows: one car between two moments (at most 24 h, API: GET /api/units/route). */
export interface RouteQuery { car: string; from: Date; to: Date }

const HOUR = 3600000;
const MAX_MS = 24 * HOUR;
const KEEP_DAYS = 30;

type Preset = "1h" | "4h" | "today" | "yesterday" | "custom";

function presetRange(p: Preset, now = new Date()): { from: Date; to: Date } | null {
  const midnight = new Date(now); midnight.setHours(0, 0, 0, 0);
  switch (p) {
    case "1h": return { from: new Date(now.getTime() - HOUR), to: now };
    case "4h": return { from: new Date(now.getTime() - 4 * HOUR), to: now };
    case "today": return { from: midnight, to: now };
    case "yesterday": { const y = new Date(midnight); y.setDate(y.getDate() - 1); return { from: y, to: midnight }; }
    default: return null;
  }
}

/** datetime-local value ("2026-11-19T08:30") in local time. */
const localInput = (d: Date) => new Date(d.getTime() - d.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
const time = (ms: number | string) => new Date(ms).toLocaleTimeString(locale(), { hour: "2-digit", minute: "2-digit" });
const dayTime = (ms: number | string) => new Date(ms).toLocaleString(locale(), { day: "numeric", month: "numeric", hour: "2-digit", minute: "2-digit" });

export function useCarRoute(query: RouteQuery | null) {
  return useQuery({
    queryKey: ["car-route", query?.car, query?.from.getTime(), query?.to.getTime()],
    queryFn: () => api<RoutePoint[]>(`/api/units/route?${q({ car: query!.car, from: query!.from.toISOString(), to: query!.to.toISOString() })}`),
    enabled: query != null,
    staleTime: 60000,
  });
}

/** Panel in the map window: car + period, summary, time slider with play. */
export function RoutePanel({ request, query, points, loading, error, playhead, onPlayhead, onShow, onClose }: {
  /** Set by the car popup's "Show route" (n changes on every click): shows that car's last hour. */
  request: { car: string; n: number } | null;
  query: RouteQuery | null;
  points: RoutePoint[] | undefined;
  loading: boolean;
  error: string | null;
  playhead: number | null;
  onPlayhead: (t: number) => void;
  onShow: (q: RouteQuery) => void;
  onClose: () => void;
}) {
  const [car, setCar] = useState(request?.car ?? "");
  const [preset, setPreset] = useState<Preset>("1h");
  const [from, setFrom] = useState(() => localInput(new Date(Date.now() - HOUR)));
  const [to, setTo] = useState(() => localInput(new Date()));
  const [problem, setProblem] = useState<string | null>(null);
  const [playing, setPlaying] = useState(false);
  const [speed, setSpeed] = useState(60);


  function submit(e?: FormEvent, carOverride?: string, presetOverride?: Preset) {
    e?.preventDefault();
    const c = (carOverride ?? car).trim();
    const p = presetOverride ?? preset;
    if (!c) { setProblem(t("Enter a car number.")); return; }
    const range = p === "custom" ? { from: new Date(from), to: new Date(to) } : presetRange(p)!;
    if (!(range.from < range.to)) { setProblem(t("The start must be before the end.")); return; }
    if (range.to.getTime() - range.from.getTime() > MAX_MS + 60000) { setProblem(t("At most 24 hours at once.")); return; }
    if (range.from.getTime() < Date.now() - KEEP_DAYS * 24 * HOUR) { setProblem(t("Car positions are kept for {n} days.", { n: KEEP_DAYS })); return; }
    setProblem(null);
    setPlaying(false);
    onShow({ car: c, ...range });
  }

  // the popup's "Show route" opens the panel with a car: show its last hour right away
  useEffect(() => {
    if (!request) return;
    setCar(request.car);
    setPreset("1h");
    submit(undefined, request.car, "1h");
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [request?.n]);

  const stats = useMemo(() => (points?.length ? routeStats(points) : null), [points]);
  const start = points?.length ? new Date(points[0].at).getTime() : null;
  const end = points?.length ? new Date(points[points.length - 1].at).getTime() : null;

  // play: move the playhead `speed` times faster than real time
  useEffect(() => {
    if (!playing || start == null || end == null) return;
    const id = setInterval(() => {
      const next = (playhead ?? start) + speed * 200;
      if (next >= end) { onPlayhead(end); setPlaying(false); } else onPlayhead(next);
    }, 200);
    return () => clearInterval(id);
  }, [playing, playhead, speed, start, end, onPlayhead]);

  const here = points?.length ? positionAt(points, playhead ?? start!) : null;
  const hereStatus = here ? UNIT_STATUSES.find(s => s[0] === statusName(here.status))?.[1] : null;
  const sameDay = query && query.from.toDateString() === new Date().toDateString() && query.to.toDateString() === new Date().toDateString();
  const fmt = sameDay ? time : dayTime;

  return (
    <div className="route-panel" role="dialog" aria-label={t("Car route")}>
      <form className="route-form" onSubmit={submit}>
        <b>{t("Route")}</b>
        <input value={car} onChange={e => setCar(e.target.value)} placeholder={t("Car number")} aria-label={t("Car number")} size={6} />
        <select value={preset} onChange={e => setPreset(e.target.value as Preset)} aria-label={t("Period")}>
          <option value="1h">{t("Last hour")}</option>
          <option value="4h">{t("Last 4 hours")}</option>
          <option value="today">{t("Today")}</option>
          <option value="yesterday">{t("Yesterday")}</option>
          <option value="custom">{t("Custom…")}</option>
        </select>
        {preset === "custom" && (
          <>
            <input type="datetime-local" value={from} onChange={e => setFrom(e.target.value)} aria-label={t("From")} />
            <input type="datetime-local" value={to} onChange={e => setTo(e.target.value)} aria-label={t("To")} />
          </>
        )}
        <button type="submit" className="primary">{t("Show")}</button>
        <button type="button" onClick={onClose} aria-label={t("Close")}>×</button>
      </form>

      {(problem || error) && <p className="error small">{problem ?? error}</p>}
      {loading && <p className="muted small">{t("Loading…")}</p>}
      {query && points && !loading && points.length === 0 && (
        <p className="muted small">{t("No positions for car {car} in this period.", { car: query.car })}</p>
      )}
      {query && stats && start != null && end != null && (
        <>
          <p className="route-summary small">
            {t("Car {car}", { car: query.car })} · {fmt(start)}–{fmt(end)} · {stats.km.toLocaleString(locale())} km · {t("{n} stops", { n: stats.stops.length })}
          </p>
          <div className="route-player">
            <button type="button" onClick={() => { if (!playing && (playhead ?? start) >= end) onPlayhead(start); setPlaying(p => !p); }}
              aria-label={playing ? t("Pause") : t("Play")}>{playing ? "⏸" : "▶"}</button>
            <input type="range" min={start} max={end} step={1000} value={playhead ?? start} aria-label={t("Time")}
              onChange={e => { setPlaying(false); onPlayhead(Number(e.target.value)); }} />
            <select value={speed} onChange={e => setSpeed(Number(e.target.value))} aria-label={t("Speed")}>
              {[1, 10, 60, 300].map(s => <option key={s} value={s}>{s}×</option>)}
            </select>
            <span className="route-now small">{here ? <>{fmt(here.at)} · <i className={`dot ${statusName(here.status)}`} />{hereStatus}</> : null}</span>
          </div>
        </>
      )}
    </div>
  );
}

const cssColor = (name: string, fallback: string) =>
  (typeof document !== "undefined" && getComputedStyle(document.documentElement).getPropertyValue(`--${name}`).trim()) || fallback;

/** The route on the map: coloured by status, A / B, stops, and the car at the playhead. */
export function RouteLayer({ points, playhead }: { points: RoutePoint[]; playhead: number | null }) {
  const map = useMap();
  const segments = useMemo(() => statusSegments(points), [points]);
  const stats = useMemo(() => routeStats(points), [points]);
  const key = points.length ? `${points[0].at}|${points.at(-1)!.at}|${points.length}` : "";
  useEffect(() => {
    if (points.length > 1) map.fitBounds(L.latLngBounds(points.map(p => [p.lat, p.lng])), { padding: [60, 60], maxZoom: 16 });
    else if (points.length === 1) map.setView([points[0].lat, points[0].lng], 16);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, map]);
  if (!points.length) return null;

  const first = points[0], last = points[points.length - 1];
  const here = positionAt(points, playhead ?? new Date(first.at).getTime());
  return (
    <>
      {segments.map((s, i) => (
        <Polyline key={i} positions={s.path} pathOptions={{ color: cssColor(s.status, "#2563eb"), weight: 5, opacity: .85 }} />
      ))}
      <Marker position={[first.lat, first.lng]} icon={routeFlag("A")}><Tooltip direction="top">{t("Start")} {time(first.at)}</Tooltip></Marker>
      <Marker position={[last.lat, last.lng]} icon={routeFlag("B")}><Tooltip direction="top">{t("End")} {time(last.at)}</Tooltip></Marker>
      {stats.stops.map(s => (
        <Marker key={s.from} position={[s.lat, s.lng]} icon={STOP_ICON} zIndexOffset={300}>
          <Tooltip direction="top">{t("Stop")} {time(s.from)}–{time(s.to)} · {t("{n} min", { n: s.minutes })}</Tooltip>
        </Marker>
      ))}
      {here && <Marker position={[here.lat, here.lng]} icon={carIcon(statusName(here.status))} zIndexOffset={2000} />}
    </>
  );
}

const STOP_ICON = L.divIcon({ className: "", iconSize: [22, 22], iconAnchor: [11, 11], html: '<div class="route-stop">⏸</div>' });
const flags: Record<string, L.DivIcon> = {};
function routeFlag(letter: "A" | "B") {
  return (flags[letter] ??= L.divIcon({ className: "", iconSize: [26, 26], iconAnchor: [13, 13], html: `<div class="flag ${letter}">${letter}</div>` }));
}
const cars: Record<string, L.DivIcon> = {};
function carIcon(status: string) {
  return (cars[status] ??= L.divIcon({
    className: "", iconSize: [26, 26], iconAnchor: [13, 13],
    html: `<div class="route-car ${status}">🚕</div>`,
  }));
}

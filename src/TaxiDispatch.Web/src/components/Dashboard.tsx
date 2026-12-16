import { useMemo, useState, type ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import {
  Bar, BarChart, CartesianGrid, Legend, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis, LabelList,
} from "recharts";
import { api, auth, q } from "../api/client";
import { can } from "../admin/useCrud";
import { TopNav } from "./TopNav";
import { starText } from "./RatingAlerts";
import type { RatingStats } from "../api/types";

import { t, locale } from "../i18n";
import { LanguagePicker } from "./LanguagePicker";
import { ThemePicker } from "./ThemePicker";
import { Brand } from "./Brand";
// ---- API shape (/api/stats/dashboard) ----
interface Day {
  date: string; successful: number; cancelled: number; unhandled: number; noCustomer: number;
  earnings: Record<string, number>; channels: Record<string, number>; categories: Record<string, number>; hoursActive: number;
}
interface Stats {
  from: string; to: string; currency: string;
  successfulRides: number; totalEarnings: number; driverEarnings: number; companyEarnings: number;
  previousTotalEarnings: number; earningsChangePercent: number | null;
  paymentTypes: string[]; sources: string[]; categories: string[];
  days: Day[]; peakHours: { hour: number; successful: number; cancelled: number }[];
  pickupRadius: { bucket: number; label: string; source: string; all: number; successful: number }[];
  hoursAvailableFrom: string;
}

// Reference palette (dataviz skill), categorical slots in fixed order — never cycled.
const SERIES = ["#2a78d6", "#eb6834", "#1baf7a", "#eda100", "#e87ba4", "#008300", "#6250d6", "#e34948"];
const OTHER = "#8a8f98";
// trip outcomes, validated as a stack in this order (see CLAUDE.md): success, cancelled, unhandled, no customer
const OUTCOMES = [
  { key: "successful", label: t("Successful"), color: "#1baf7a" },
  { key: "cancelled", label: t("Cancelled"), color: "#e34948" },
  { key: "unhandled", label: t("Unhandled"), color: "#eda100" },
  { key: "noCustomer", label: t("No customer"), color: "#6250d6" },
] as const;
const MAX_SERIES = 8;
/** Line markers: filled with the series colour, 2px surface ring (dataviz mark spec). */
const dot = (color: string, r = 4) => ({ r, fill: color, stroke: "#fff", strokeWidth: 2 });

const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
const addDays = (d: Date, n: number) => { const x = new Date(d); x.setDate(x.getDate() + n); return x; };
const dayLabel = (s: string) => { const [, m, d] = s.split("-"); return `${Number(d)}.${Number(m)}.`; };

function presets(): { key: string; label: string; from: string; to: string }[] {
  const today = new Date();
  const first = new Date(today.getFullYear(), today.getMonth(), 1);
  const lastMonthEnd = addDays(first, -1);
  return [
    { key: "today", label: t("Today"), from: iso(today), to: iso(today) },
    { key: "yesterday", label: t("Yesterday"), from: iso(addDays(today, -1)), to: iso(addDays(today, -1)) },
    { key: "7d", label: t("Last 7 days"), from: iso(addDays(today, -6)), to: iso(today) },
    { key: "month", label: t("This month"), from: iso(first), to: iso(today) },
    { key: "lastmonth", label: t("Last month"), from: iso(new Date(lastMonthEnd.getFullYear(), lastMonthEnd.getMonth(), 1)), to: iso(lastMonthEnd) },
  ];
}

function readPeriod() {
  const p = new URLSearchParams(location.search);
  const def = presets()[2];
  return { from: p.get("from") ?? def.from, to: p.get("to") ?? def.to };
}

/** Admin / supervisor dashboard: rides, earnings and driver activity for a period (live + archived rides). */
export function Dashboard() {
  const [period, setPeriod] = useState(readPeriod);
  const [table, setTable] = useState(false);
  const choose = (from: string, to: string) => {
    setPeriod({ from, to });
    history.replaceState(null, "", `?${q({ from, to })}`);
  };
  const stats = useQuery({
    queryKey: ["dashboard", period],
    queryFn: () => api<Stats>(`/api/stats/dashboard?${q(period)}`),
    refetchInterval: 60000,
    placeholderData: prev => prev,
    enabled: can("supervisor"),
  });
  const s = stats.data;
  const money = useMemo(() => {
    const f = new Intl.NumberFormat(locale(), { style: "currency", currency: s?.currency ?? "EUR" });
    return (v: number) => f.format(v);
  }, [s?.currency]);
  const user = auth.user();

  return (
    <div className="dashboard">
      <header className="top">
        <Brand />
        <TopNav />
        <LanguagePicker style={{ marginLeft: "auto" }} />
        <ThemePicker />
        <span className="user">{user?.name}</span>
        <button onClick={() => void auth.logout()}>{t("Log out")}</button>
      </header>
      <main className="dash-main">
        {!can("supervisor") ? <p className="pad muted">{t("The dashboard is for supervisors and admins.")}</p> : <>
          <div className="dash-toolbar">
            <div className="presets" role="group" aria-label={t("Period")}>
              {presets().map(p => (
                <button key={p.key} className={p.from === period.from && p.to === period.to ? "active" : ""} onClick={() => choose(p.from, p.to)}>
                  {p.label}
                </button>
              ))}
            </div>
            <label className="date">{t("From")} <input type="date" value={period.from} max={period.to} onChange={e => e.target.value && choose(e.target.value, period.to)} /></label>
            <label className="date">{t("To")} <input type="date" value={period.to} min={period.from} onChange={e => e.target.value && choose(period.from, e.target.value)} /></label>
            <label className="check table-toggle"><input type="checkbox" checked={table} onChange={e => setTable(e.target.checked)} />{" "}{t("Show as tables")}</label>
            {stats.isFetching && <span className="muted small">{t("Updating…")}</span>}
          </div>
          {stats.error && <p className="error pad">{stats.error.message}</p>}
          {s && <>
            <div className="kpis">
              <Kpi icon="🚕" value={s.successfulRides.toLocaleString(locale())} label={t("Successful rides")} />
              <Kpi icon="💶" value={money(s.totalEarnings)} label={t("Total earnings")} />
              <Kpi icon="👤" value={money(s.driverEarnings)} label={t("Driver earnings")} />
              <Kpi icon="🏢" value={money(s.companyEarnings)} label={t("Company earnings")} />
            </div>
            <div className="dash-grid">
              <TripActivity s={s} table={table} />
              <Earnings s={s} money={money} table={table} />
              <HoursActive s={s} table={table} />
              <Channels s={s} table={table} />
              <Categories s={s} table={table} />
              <PeakHours s={s} table={table} />
              <PickupRadius s={s} table={table} />
              <Ratings period={period} />
            </div>
          </>}
        </>}
      </main>
    </div>
  );
}

/** Customers' ratings (ride-end email) given in the period: average, count per stars, the 1–2 star ones. */
function Ratings({ period }: { period: { from: string; to: string } }) {
  const r = useQuery({
    queryKey: ["ratings", "stats", period],
    queryFn: () => api<RatingStats>(`/api/ratings/stats?${q(period)}`),
    refetchInterval: 60000,
    placeholderData: prev => prev,
  });
  const d = r.data;
  const max = Math.max(1, ...(d?.byStars ?? [0]));
  return (
    <Card title={t("Customer ratings")} extra={d?.average != null && (
      <span className="rating-average"><span className="stars">★</span>{" "}
        <b>{d.average.toLocaleString(locale(), { minimumFractionDigits: 1, maximumFractionDigits: 1 })}</b>{" "}
        <span className="muted small">{t("{n} ratings", { n: d.count })}</span></span>)}>
      {!d ? null : d.count === 0 ? <p className="muted small chart-empty">{t("No ratings in this period.")}</p> : <>
        <div className="rating-bars">
          {[5, 4, 3, 2, 1].map(n => (
            <div key={n} className="rating-bar">
              <span className="rating-bar-label">{n} ★</span>
              <span className="rating-bar-track"><span style={{ width: `${(d.byStars[n - 1] / max) * 100}%` }} /></span>
              <span className="rating-bar-count">{d.byStars[n - 1].toLocaleString(locale())}</span>
            </div>
          ))}
        </div>
        <h3 className="rating-low-head">{t("Low ratings (1–2 stars)")}</h3>
        {d.low.length === 0 ? <p className="muted small">{t("None.")}</p> : (
          <ul className="rating-list">
            {d.low.map(x => (
              <li key={x.id}>
                <span className="stars">{starText(x.stars)}</span>{" "}
                <span className="muted small">{new Date(x.createdAt).toLocaleString(locale(), { dateStyle: "short", timeStyle: "short" })}
                  {" · "}{t("Ride #{id}", { id: x.rideId })}{x.driver ? ` · ${x.driver}` : ""}</span>
                {x.comment && <div>{x.comment}</div>}
              </li>
            ))}
          </ul>
        )}
      </>}
    </Card>
  );
}

function Kpi({ icon, value, label }: { icon: string; value: string; label: string }) {
  return (
    <div className="kpi">
      <span className="kpi-icon" aria-hidden>{icon}</span>
      <div><b>{value}</b><span>{label}</span></div>
    </div>
  );
}

function Card({ title, children, extra, wide }: { title: ReactNode; children: ReactNode; extra?: ReactNode; wide?: boolean }) {
  return (
    <section className={`dash-card${wide ? " wide" : ""}`}>
      <div className="dash-card-head"><h2>{title}</h2>{extra}</div>
      {children}
    </section>
  );
}

const axis = { stroke: "var(--muted)", fontSize: 12, tickLine: false, axisLine: false } as const;
const grid = <CartesianGrid stroke="var(--border)" vertical={false} />;
const tooltipStyle = { contentStyle: { borderRadius: 8, border: "1px solid var(--border)", fontSize: 13 }, labelStyle: { color: "var(--text)", fontWeight: 600 } };

function Empty({ show }: { show: boolean }) {
  return show ? <p className="muted small chart-empty">{t("No rides in this period.")}</p> : null;
}

/** Rows: one per x value; columns: the series. Shown instead of the chart when "Show as tables" is on. */
function DataTable({ head, rows }: { head: string[]; rows: (string | number)[][] }) {
  return (
    <div className="table-wrap">
      <table className="grid dash-table">
        <thead><tr>{head.map(h => <th key={h}>{h}</th>)}</tr></thead>
        <tbody>{rows.map((r, i) => <tr key={i}>{r.map((c, j) => <td key={j}>{c}</td>)}</tr>)}</tbody>
      </table>
    </div>
  );
}

/** Keeps the 7 biggest series by total and folds the rest into "Other" (never a 9th colour). */
function topSeries(names: string[], total: (name: string) => number, keepLast?: string) {
  const sorted = [...names].sort((a, b) => total(b) - total(a));
  if (sorted.length <= MAX_SERIES) return { shown: names, other: [] as string[] };
  const shown = sorted.slice(0, MAX_SERIES - 1);
  if (keepLast && names.includes(keepLast) && !shown.includes(keepLast)) shown[shown.length - 1] = keepLast;
  return { shown: names.filter(n => shown.includes(n)), other: names.filter(n => !shown.includes(n)) };
}

function TripActivity({ s, table }: { s: Stats; table: boolean }) {
  const data = s.days.map(d => ({ ...d, label: dayLabel(d.date) }));
  const total = s.days.reduce((n, d) => n + d.successful + d.cancelled + d.unhandled + d.noCustomer, 0);
  return (
    <Card title={t("Trip activity (total: {n})", { n: total.toLocaleString(locale()) })}>
      {table ? <DataTable head={[t("Day"), ...OUTCOMES.map(o => o.label)]} rows={data.map(d => [d.label, d.successful, d.cancelled, d.unhandled, d.noCustomer])} />
        : <ResponsiveContainer width="100%" height={280}>
          <BarChart data={data} margin={{ top: 8, right: 8, left: -8, bottom: 0 }}>
            {grid}
            <XAxis dataKey="label" {...axis} />
            <YAxis allowDecimals={false} {...axis} />
            <Tooltip {...tooltipStyle} cursor={{ fill: "rgba(0,0,0,.04)" }} />
            <Legend iconType="circle" wrapperStyle={{ fontSize: 13 }} />
            {OUTCOMES.map((o, i) => (
              <Bar isAnimationActive={false} key={o.key} dataKey={o.key} name={o.label} stackId="a" fill={o.color} stroke="var(--panel)" strokeWidth={2}
                maxBarSize={36} radius={i === OUTCOMES.length - 1 ? [4, 4, 0, 0] : 0} />
            ))}
          </BarChart>
        </ResponsiveContainer>}
      <Empty show={total === 0} />
    </Card>
  );
}

function Earnings({ s, money, table }: { s: Stats; money: (v: number) => string; table: boolean }) {
  const totals = Object.fromEntries(s.paymentTypes.map(p => [p, s.days.reduce((n, d) => n + (d.earnings[p] ?? 0), 0)]));
  const data = s.days.map(d => ({ label: dayLabel(d.date), ...Object.fromEntries(s.paymentTypes.map(p => [p, d.earnings[p] ?? 0])) }));
  const change = s.earningsChangePercent;
  return (
    <Card title={t("Total earnings")} extra={change != null &&
      <span className={`change ${change >= 0 ? "up" : "down"}`} title={t("Previous period: {amount}", { amount: money(s.previousTotalEarnings) })}>
        {change >= 0 ? "▲" : "▼"} {Math.abs(change).toLocaleString(locale())} %
      </span>}>
      <p className="hero-number">{money(s.totalEarnings)}</p>
      <div className="pay-chips">
        {s.paymentTypes.map((p, i) => (
          <span key={p} className="pay-chip"><i style={{ background: SERIES[i % SERIES.length] }} />{p}<b>{money(totals[p])}</b></span>
        ))}
      </div>
      {table ? <DataTable head={[t("Day"), ...s.paymentTypes]} rows={data.map(d => [d.label, ...s.paymentTypes.map(p => money((d as Record<string, number | string>)[p] as number))])} />
        : <ResponsiveContainer width="100%" height={200}>
          <LineChart data={data} margin={{ top: 8, right: 8, left: 8, bottom: 0 }}>
            {grid}
            <XAxis dataKey="label" {...axis} />
            <YAxis {...axis} tickFormatter={v => Number(v).toLocaleString(locale())} />
            <Tooltip {...tooltipStyle} formatter={(v: number) => money(v)} />
            {s.paymentTypes.map((p, i) => (
              <Line isAnimationActive={false} key={p} dataKey={p} stroke={SERIES[i % SERIES.length]} strokeWidth={2} dot={dot(SERIES[i % SERIES.length])} activeDot={dot(SERIES[i % SERIES.length], 6)} />
            ))}
          </LineChart>
        </ResponsiveContainer>}
      <Empty show={s.totalEarnings === 0} />
    </Card>
  );
}

function HoursActive({ s, table }: { s: Stats; table: boolean }) {
  const data = s.days.map(d => ({ label: dayLabel(d.date), hours: d.hoursActive }));
  const total = s.days.reduce((n, d) => n + d.hoursActive, 0);
  const partial = s.from < s.hoursAvailableFrom;
  return (
    <Card title={t("Hours active (total: {n} h)", { n: total.toLocaleString(locale(), { maximumFractionDigits: 1 }) })}>
      {table ? <DataTable head={[t("Day"), t("Hours online")]} rows={data.map(d => [d.label, d.hours])} />
        : <ResponsiveContainer width="100%" height={240}>
          <LineChart data={data} margin={{ top: 8, right: 8, left: -8, bottom: 0 }}>
            {grid}
            <XAxis dataKey="label" {...axis} />
            <YAxis {...axis} />
            <Tooltip {...tooltipStyle} formatter={(v: number) => [`${v} h`, t("Cars online")]} />
            <Line isAnimationActive={false} dataKey="hours" name={t("Cars online")} stroke={SERIES[3]} strokeWidth={2} dot={dot(SERIES[3])} activeDot={dot(SERIES[3], 6)} />
          </LineChart>
        </ResponsiveContainer>}
      <p className="muted small">{t("Time cars were online (not offline) in the fleet feed.")}{partial && ` ${t("The car track is kept 30 days: no hours before {day}", { day: dayLabel(s.hoursAvailableFrom) })}`}</p>
    </Card>
  );
}

function MultiLine({ title, s, names, value, table, otherLabel = t("Other"), keepLast }: {
  title: string; s: Stats; names: string[]; value: (d: Day, name: string) => number; table: boolean;
  otherLabel?: string; keepLast?: string;
}) {
  const sum = (n: string) => s.days.reduce((tItem, d) => tItem + value(d, n), 0);
  const { shown, other } = topSeries(names, sum, keepLast);
  const series = other.length ? [...shown, otherLabel] : shown;
  const lineColor = (n: string, i: number) => (n === otherLabel && other.length ? OTHER : SERIES[i % SERIES.length]);
  const data = s.days.map(d => ({
    label: dayLabel(d.date),
    ...Object.fromEntries(shown.map(n => [n, value(d, n)])),
    ...(other.length ? { [otherLabel]: other.reduce((tItem, n) => tItem + value(d, n), 0) } : {}),
  }));
  return (
    <Card title={title}>
      {table ? <DataTable head={[t("Day"), ...series.map(n => t(n))]} rows={data.map(d => [d.label, ...series.map(n => (d as Record<string, number | string>)[n])])} />
        : <ResponsiveContainer width="100%" height={240}>
          <LineChart data={data} margin={{ top: 8, right: 8, left: -8, bottom: 0 }}>
            {grid}
            <XAxis dataKey="label" {...axis} />
            <YAxis allowDecimals={false} {...axis} />
            <Tooltip {...tooltipStyle} />
            {series.length > 1 && <Legend iconType="circle" wrapperStyle={{ fontSize: 13 }} />}
            {series.map((n, i) => (
              <Line isAnimationActive={false} key={n} dataKey={n} name={t(n)} stroke={lineColor(n, i)} strokeWidth={2}
                dot={dot(lineColor(n, i))} activeDot={dot(lineColor(n, i), 6)} />
            ))}
          </LineChart>
        </ResponsiveContainer>}
      <Empty show={names.length === 0} />
    </Card>
  );
}

function Channels({ s, table }: { s: Stats; table: boolean }) {
  return <MultiLine title={t("Booking channels")} s={s} names={s.sources} value={(d, n) => d.channels[n] ?? 0} table={table} />;
}

function Categories({ s, table }: { s: Stats; table: boolean }) {
  return <MultiLine title={t("Special requests")} s={s} names={s.categories} value={(d, n) => d.categories[n] ?? 0} table={table}
    otherLabel={t("Other requests")} keepLast="No special request" />;
}

function PeakHours({ s, table }: { s: Stats; table: boolean }) {
  const total = s.peakHours.reduce((n, h) => n + h.successful + h.cancelled, 0);
  return (
    <Card title={t("Peak hours")} wide>
      {table ? <DataTable head={[t("Hour"), t("Successful"), t("Cancelled")]} rows={s.peakHours.map(h => [h.hour, h.successful, h.cancelled])} />
        : <ResponsiveContainer width="100%" height={260}>
          <BarChart data={s.peakHours} margin={{ top: 8, right: 8, left: -8, bottom: 0 }}>
            {grid}
            <XAxis dataKey="hour" {...axis} interval={0} />
            <YAxis allowDecimals={false} {...axis} />
            <Tooltip {...tooltipStyle} labelFormatter={h => `${h}:00 – ${h}:59`} cursor={{ fill: "rgba(0,0,0,.04)" }} />
            <Legend iconType="circle" wrapperStyle={{ fontSize: 13 }} />
            <Bar isAnimationActive={false} dataKey="successful" name={t("Successful")} stackId="h" fill={OUTCOMES[0].color} stroke="var(--panel)" strokeWidth={2} maxBarSize={28} />
            <Bar isAnimationActive={false} dataKey="cancelled" name={t("Cancelled")} stackId="h" fill={OUTCOMES[1].color} stroke="var(--panel)" strokeWidth={2} maxBarSize={28} radius={[4, 4, 0, 0]} />
          </BarChart>
        </ResponsiveContainer>}
      <Empty show={total === 0} />
    </Card>
  );
}

const RADIUS_LABELS = ["0–500 m", "500–1000 m", "1–1.5 km", "1.5–2 km", "2–3 km", "3–4 km", "4–5 km", "5 km +"];

function PickupRadius({ s, table }: { s: Stats; table: boolean }) {
  const sources = [...new Set(s.pickupRadius.map(r => r.source))];
  const [off, setOff] = useState<string[]>([]);
  const data = RADIUS_LABELS.map((label, bucket) => {
    const rows = s.pickupRadius.filter(r => r.bucket === bucket && !off.includes(r.source));
    const all = rows.reduce((n, r) => n + r.all, 0), ok = rows.reduce((n, r) => n + r.successful, 0);
    return { label, all, successful: ok, rate: all ? Math.round(ok / all * 100) : null };
  });
  const any = data.some(d => d.all > 0);
  return (
    <Card title={t("Driver pickup radius")} wide extra={sources.length > 1 &&
      <div className="source-chips">
        {sources.map(src => (
          <label key={src} className="check"><input type="checkbox" checked={!off.includes(src)}
            onChange={e => setOff(o => e.target.checked ? o.filter(x => x !== src) : [...o, src])} /> {src}</label>
        ))}
      </div>}>
      <p className="muted small">{t("Straight-line distance from the assigned car to the pickup. Success rate = completed of assigned.")}</p>
      {table ? <DataTable head={[t("Distance"), t("Assigned"), t("Completed"), t("Success rate")]} rows={data.map(d => [d.label, d.all, d.successful, d.rate == null ? "–" : `${d.rate} %`])} />
        : <ResponsiveContainer width="100%" height={260}>
          <BarChart data={data} margin={{ top: 22, right: 8, left: -8, bottom: 0 }} barGap={2}>
            {grid}
            <XAxis dataKey="label" {...axis} interval={0} />
            <YAxis allowDecimals={false} {...axis} />
            <Tooltip {...tooltipStyle} cursor={{ fill: "rgba(0,0,0,.04)" }}
              formatter={(v: number, name: string) => [v, name]}
              labelFormatter={(l, p) => { const r = p?.[0]?.payload?.rate; return r == null ? l : `${l} · ${t("{n} % success", { n: r })}`; }} />
            <Legend iconType="circle" wrapperStyle={{ fontSize: 13 }} />
            <Bar isAnimationActive={false} dataKey="all" name={t("Assigned")} fill="#c9ccd1" maxBarSize={28} radius={[4, 4, 0, 0]} />
            <Bar isAnimationActive={false} dataKey="successful" name={t("Completed")} fill={OUTCOMES[0].color} maxBarSize={28} radius={[4, 4, 0, 0]}>
              <LabelList dataKey="rate" position="top" formatter={(v: number | null) => (v == null ? "" : `${v}%`)}
                style={{ fontSize: 11, fill: "var(--muted)" }} />
            </Bar>
          </BarChart>
        </ResponsiveContainer>}
      <Empty show={!any} />
    </Card>
  );
}

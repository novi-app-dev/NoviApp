// Test data generator: finished rides for taxi_history, open rides for taxi_dispatch, car tracks for unit_positions.
// Usage: node seed.mjs <ref.json> <outDir> [historyCount=20000] [liveCount=70]
// Routes come from the local OSRM (127.0.0.1:5000). Output: history.csv, rides.csv, offers.csv, categories.csv,
// positions.csv, days.txt (UTC days that need a unit_positions partition). load.sh loads them.
import fs from "node:fs";
import path from "node:path";

const [refFile, outDir, histArg, liveArg] = process.argv.slice(2);
const HISTORY = Number(histArg ?? 20000), LIVE = Number(liveArg ?? 70);
const OSRM = process.env.OSRM ?? "http://127.0.0.1:5000";
const DAYS = 21;               // finished rides spread over the last 21 days (tracks are kept 30)
const STEP = 10;               // seconds between track points while moving
const ref = JSON.parse(fs.readFileSync(refFile, "utf8"));
const NOW = Date.parse(ref.now);

// ---------- random helpers (seeded so a re-run gives the same data) ----------
let seed = 20261209;
const rnd = () => ((seed = (seed * 1664525 + 1013904223) >>> 0) / 4294967296);
const int = (a, b) => a + Math.floor(rnd() * (b - a + 1));
const pick = a => a[Math.floor(rnd() * a.length)];
const chance = p => rnd() < p;
const weighted = pairs => { let r = rnd() * pairs.reduce((s, p) => s + p[1], 0); for (const [v, w] of pairs) if ((r -= w) < 0) return v; return pairs.at(-1)[0]; };
const round10 = x => Math.round(x * 10) / 10;           // tariff prices: 0.10
const cents = x => Math.round(x * 100) / 100;

// ---------- geo ----------
const R = 6371000, rad = d => d * Math.PI / 180;
function dist(a, b) {
  const dLat = rad(b.lat - a.lat), dLng = rad(b.lng - a.lng);
  const h = Math.sin(dLat / 2) ** 2 + Math.cos(rad(a.lat)) * Math.cos(rad(b.lat)) * Math.sin(dLng / 2) ** 2;
  return 2 * R * Math.asin(Math.sqrt(h));
}
function bearing(a, b) {
  const y = Math.sin(rad(b.lng - a.lng)) * Math.cos(rad(b.lat));
  const x = Math.cos(rad(a.lat)) * Math.sin(rad(b.lat)) - Math.sin(rad(a.lat)) * Math.cos(rad(b.lat)) * Math.cos(rad(b.lng - a.lng));
  return Math.round((Math.atan2(y, x) * 180 / Math.PI + 360) % 360);
}
function inPolygon(p, poly) { // poly = [[lat, lng], ...]
  let inside = false;
  for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) {
    const [yi, xi] = poly[i], [yj, xj] = poly[j];
    if ((yi > p.lat) !== (yj > p.lat) && p.lng < (xj - xi) * (p.lat - yi) / (yj - yi) + xi) inside = !inside;
  }
  return inside;
}
const zoneOf = p => ref.zones.find(z => inPolygon(p, z.p)) ?? null;
const standOf = p => ref.stands.find(s => s.p?.length >= 3 && inPolygon(p, s.p)) ?? null;

const CENTER = { lat: 46.0514, lng: 14.5060 };
const pois = ref.pois.map(p => ({ t: p.t, lat: +p.lat, lng: +p.lng })).filter(p => p.t && p.t.length > 2);
const near = pois.filter(p => dist(p, CENTER) < 7000);
const FAR = [
  { t: "Letališče Jožeta Pučnika Ljubljana, Zgornji Brnik", lat: 46.2310, lng: 14.4563 },
  { t: "Bled, Cesta svobode 1", lat: 46.3663, lng: 14.1130 },
  { t: "Celje, Krekov trg 3", lat: 46.2297, lng: 15.2668 },
  { t: "Postojna, Jamska cesta 30", lat: 45.7826, lng: 14.2040 },
  { t: "Kranj, Glavni trg 1", lat: 46.2389, lng: 14.3556 },
  { t: "Novo mesto, Glavni trg 7", lat: 45.8036, lng: 15.1690 },
];
function poiAround(from, minM, maxM) {
  for (let i = 0; i < 80; i++) { const p = pick(pois); const d = dist(from, p); if (d >= minM && d <= maxM) return p; }
  return pick(near);
}
function destinationFor(pickup) {
  return weighted([
    [() => poiAround(pickup, 1000, 6000), 70], [() => poiAround(pickup, 6000, 16000), 21],
    [() => FAR[0], 6], [() => pick(FAR.slice(1)), 3],
  ])();
}

// ---------- OSRM ----------
async function route(a, b) {
  const url = `${OSRM}/route/v1/driving/${a.lng},${a.lat};${b.lng},${b.lat}?overview=full&geometries=geojson`;
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      const r = await fetch(url);
      if (!r.ok) continue;
      const j = await r.json();
      const rt = j.routes?.[0];
      if (!rt) return null;
      return { m: rt.distance, s: rt.duration, pts: rt.geometry.coordinates.map(([lng, lat]) => ({ lat, lng })) };
    } catch { /* retry */ }
  }
  return null;
}
async function pool(items, n, fn) {
  let i = 0, done = 0;
  await Promise.all(Array.from({ length: n }, async () => {
    while (i < items.length) { const k = i++; await fn(items[k], k); if (++done % 2000 === 0) console.error(`  routes ${done}/${items.length}`); }
  }));
}

// Point at a share (0..1) of a route's length.
function along(rt, share) {
  const target = rt.cum.at(-1) * share;
  let i = 1; while (i < rt.cum.length - 1 && rt.cum[i] < target) i++;
  const seg = rt.cum[i] - rt.cum[i - 1] || 1, f = Math.min(1, Math.max(0, (target - rt.cum[i - 1]) / seg));
  const a = rt.pts[i - 1], b = rt.pts[i];
  return { lat: a.lat + (b.lat - a.lat) * f, lng: a.lng + (b.lng - a.lng) * f, heading: bearing(a, b) };
}
function prep(rt) { if (!rt.cum) { rt.cum = [0]; for (let i = 1; i < rt.pts.length; i++) rt.cum.push(rt.cum[i - 1] + dist(rt.pts[i - 1], rt.pts[i])); } return rt; }

// ---------- reference data ----------
const tariffs = Object.fromEntries(ref.tariffs.map(t => [t.id, t]));
const dayTariff = ref.tariffs.find(t => t.name === "Dnevna") ?? ref.tariffs[0];
const nightTariff = ref.tariffs.find(t => t.name === "Nočna") ?? ref.tariffs.at(-1);
const pay = Object.fromEntries(ref.paymentTypes.map(p => [p.code, p]));
const payById = Object.fromEntries(ref.paymentTypes.map(p => [p.id, p]));
const user = ref.users[0];
const DEFAULT_COMMISSION = Number(ref.commission ?? 10), DEFAULT_VAT = Number(ref.vat ?? 9.5);
const drivers = ref.drivers;
const busyReal = Object.fromEntries(Object.entries(ref.busy ?? {}).map(([k, v]) => [k, new Set(v.map(Number))]));
const companies = ref.companies;
const phones = Array.from({ length: 4000 }, () => `+3864${pick(["0", "1", "1", "0", "9", "8"])}${String(int(0, 9999999)).padStart(7, "0")}`);
const callerPhone = () => phones[Math.floor(phones.length * rnd() ** 2.2)];   // some numbers call often
const FIRST = ["Ana", "Maja", "Nina", "Eva", "Petra", "Mojca", "Tjaša", "Urška", "Luka", "Jure", "Matej", "Rok", "Žiga", "Anže", "Gregor", "Tomaž", "Marko", "Peter", "John", "Anna", "Thomas", "Laura", "Michael", "Sara"];
const LAST = ["Novak", "Horvat", "Kovačič", "Krajnc", "Zupančič", "Potočnik", "Kovač", "Mlakar", "Vidmar", "Golob", "Turk", "Kos", "Smith", "Müller", "Rossi", "Bauer", "Jones", "Kralj", "Božič", "Zupan"];
const NOTES = ["Pozvoni pri vratih", "Čaka pred recepcijo", "Stranka ima veliko prtljage", "Pokliči ob prihodu", "Vhod z dvoriščne strani", "Otroški sedež", "Čaka pri glavnem vhodu", "Plača z gotovino, ima samo 50 €"];
const CANCEL = ["Stranka je preklicala", "Predolgo čakanje", "Napačen naslov", "Stranka je dobila drug prevoz", "Podvojeno naročilo"];
const NO_CAR = ["Ni prostega vozila", "Stranka je preklicala", "Predolgo čakanje"];
const HOUR_W = [3, 2, 2, 1, 1, 2, 4, 7, 8, 6, 5, 5, 6, 6, 6, 7, 8, 8, 7, 6, 6, 6, 5, 4];
const localHour = ms => new Date(ms + 3600e3).getUTCHours();   // Ljubljana in winter = UTC+1

function rideTime() {
  for (;;) {
    const t = NOW - 30 * 60e3 - rnd() * DAYS * 86400e3;
    const day = new Date(t + 3600e3).getUTCDay(), h = localHour(t);
    const w = HOUR_W[h] * ((day === 5 || day === 6) && (h >= 20 || h < 4) ? 1.6 : 1);
    if (rnd() * 13 < w) return t;
  }
}

function commercial(company, at, routeKm) {
  const t = company?.default_tariff_id ? tariffs[company.default_tariff_id] : (localHour(at) >= 22 || localHour(at) < 6 ? nightTariff : dayTariff);
  const p = company?.default_payment_type_id ? payById[company.default_payment_type_id]
    : company?.delayed_payment ? pay.INV : (chance(0.55) ? pay.CASH : pay.CARD);
  const discount = company?.discount_percent ? Number(company.discount_percent) : null;
  const base = km => Number(t.start_fee) + Math.max(km, Number(t.min_distance)) * Number(t.price_km);
  const disc = x => discount > 0 ? x * (1 - discount / 100) : x;
  const margin = Number(t.price_estimation_percentage_margin) / 100;
  return {
    t, p, discount,
    estMin: round10(disc(base(routeKm) * (1 - margin))), estMax: round10(disc(base(routeKm) * (1 + margin))),
    finalOf: (km, waitMin) => { const full = round10(base(km) + waitMin / 60 * Number(t.wait_time_hour)); return { full, final: round10(disc(full)) }; },
    vat: company?.taxable_entity && company?.default_tax_rate != null ? Number(company.default_tax_rate) : DEFAULT_VAT,
  };
}

// ---------- CSV ----------
const iso = ms => ms == null ? null : new Date(ms).toISOString();
const esc = v => v == null ? "" : typeof v === "number" || typeof v === "boolean" ? String(v) : `"${String(v).replace(/"/g, '""')}"`;
const pgArray = a => `{${a.map(s => `"${s.replace(/\\/g, "\\\\").replace(/"/g, '\\"')}"`).join(",")}}`;
const line = vals => vals.map(esc).join(",") + "\n";

fs.mkdirSync(outDir, { recursive: true });
const out = name => fs.createWriteStream(path.join(outDir, name));
const posOut = out("positions.csv");
let posRows = 0;
const days = new Set();
function pos(ms, d, p, heading, status) {
  days.add(new Date(ms).toISOString().slice(0, 10));
  posRows++;
  posOut.write(`${iso(ms)},${ref.feedIds?.[d.title] ?? 800000 + d.vehicleId},${esc(d.title)},${d.vehicleId},${p.lat.toFixed(6)},${p.lng.toFixed(6)},${heading},${status}\n`);
}
// A car driving a route from t0 for sec seconds (to share `upTo` of it), one point every STEP s.
function drive(d, rt, t0, sec, status, upTo = 1) {
  prep(rt);
  const end = sec * upTo;
  for (let s = 0; s <= end; s += STEP) { const a = along(rt, s / sec); pos(t0 + s * 1000, d, a, a.heading, status); }
  const a = along(rt, upTo); pos(t0 + end * 1000, d, a, a.heading, status);
}
function stand(d, p, heading, t0, t1, status) { for (let t = t0; t <= t1; t += 60e3) pos(t, d, p, heading, status); }

// ---------- 1. finished rides ----------
console.error(`history: ${HISTORY} rides`);
const H = [];
for (let i = 0; i < HISTORY; i++) {
  const outcome = weighted([["completed", 78], ["no_show", 4], ["cancelled_driver", 6], ["unprocessed", 8], ["deleted", 4]]);
  const source = outcome === "completed" && chance(0.08) ? "street" : weighted([["phone", 75], ["app", 14], ["web", 11]]);
  const company = source === "web" || (source !== "street" && chance(0.12)) ? pick(companies) : null;
  const pickup = chance(0.8) ? pick(near) : pick(pois);
  const T = rideTime();
  const prebook = source !== "street" && chance(0.09);
  H.push({ outcome, source, company, pickup, dest: destinationFor(pickup), T, prebook,
    start: poiAround(pickup, 400, 4000) });
}
const needsCar = h => h.outcome !== "unprocessed";
const jobs = [];
for (const h of H) { jobs.push([h, "main", h.pickup, h.dest]); if (needsCar(h) && h.source !== "street") jobs.push([h, "approach", h.start, h.pickup]); }
console.error(`  ${jobs.length} OSRM routes`);
await pool(jobs, 24, async ([h, kind, a, b]) => { h[kind] = await route(a, b); });

// timeline
for (const h of H) {
  const m = h.main ?? { m: dist(h.pickup, h.dest) * 1.3, s: dist(h.pickup, h.dest) * 1.3 / 9, pts: [h.pickup, h.dest] };
  h.main = m;
  h.created = h.prebook ? h.T - int(1, 30) * 3600e3 - int(0, 59) * 60e3 : h.T;
  h.pickupAt = h.prebook ? h.T : null;
  if (h.source === "phone") h.callAnswered = h.created - int(15, 75) * 1000;
  h.speed = 1 + rnd() * 0.35;                    // traffic: slower than OSRM
  if (h.source === "street") { h.assigned = h.created; h.arrive = h.created; h.picked = h.created; }
  else if (needsCar(h)) {
    h.assigned = h.prebook ? h.T - int(8, 20) * 60e3 : h.created + int(20, 240) * 1000;
    h.apSec = (h.approach?.s ?? 240) * h.speed;
    h.arrive = h.assigned + h.apSec * 1000;
    h.waitSec = h.outcome === "no_show" ? int(300, 720) : chance(0.7) ? int(20, 150) : int(150, 600);
    h.picked = Math.max(h.arrive, h.pickupAt ?? 0) + h.waitSec * 1000;
  }
  h.mainSec = m.s * h.speed;
  if (h.outcome === "completed" || h.outcome === "deleted") h.end = h.picked + h.mainSec * 1000;
  else if (h.outcome === "no_show") { h.cancelled = h.picked; h.end = h.cancelled; }
  else if (h.outcome === "cancelled_driver") { h.cutShare = 0.15 + rnd() * 0.7; h.cancelled = h.assigned + h.apSec * h.cutShare * 1000; h.end = h.cancelled; }
  else h.cancelled = h.created + int(2, 15) * 60e3;
}

// cars: one ride at a time per car, never inside a 15-minute slot the real feed recorded for it
const carBusy = new Map();
const slotFree = (title, from, to) => {
  const real = busyReal[title];
  if (real) for (let s = Math.floor(from / 900e3); s <= Math.floor(to / 900e3); s++) if (real.has(s)) return false;
  for (const [a, b] of carBusy.get(title) ?? []) if (from < b && to > a) return false;
  return true;
};
let noCar = 0;
for (const h of [...H].filter(needsCar).sort((a, b) => a.assigned - b.assigned)) {
  const from = h.assigned - 60e3, to = h.end + 120e3;
  let d = null;
  for (let k = 0; k < 400 && !d; k++) { const c = pick(drivers); if (slotFree(c.title, from, to)) d = c; }
  if (!d) { noCar++; h.outcome = h.outcome === "completed" || h.outcome === "deleted" ? h.outcome : "unprocessed"; h.noTrack = true; d = pick(drivers); }
  else { if (!carBusy.has(d.title)) carBusy.set(d.title, []); carBusy.get(d.title).push([from, to]); }
  h.driver = d;
}
if (noCar) console.error(`  ${noCar} rides found no car free of real feed data: kept without a track`);

// rows + tracks
H.sort((a, b) => a.created - b.created);
const histOut = out("history.csv");
const archivedAt = iso(NOW);
H.forEach((h, i) => {
  h.id = i + 1;
  const d = needsCar(h) ? h.driver : null;
  const km = cents(h.main.m / 1000), routeMin = Math.round(h.main.s / 60);
  const c = commercial(h.company, h.T, km);
  const hasPrice = h.outcome === "completed" || h.outcome === "deleted";
  let money = {};
  if (hasPrice) {
    const finalKm = cents(km * (0.98 + rnd() * 0.1));
    const waitMin = h.waitSec > 120 ? Math.floor(h.waitSec / 60) : 0;
    const { full, final } = c.finalOf(finalKm, waitMin);
    const commissionPct = d.monthly ? 0 : Number(d.commission ?? DEFAULT_COMMISSION);
    const net = cents(final / (1 + c.vat / 100));
    money = { finalKm, waitMin, full: Math.max(full, final), final, discountAmount: cents(Math.max(full, final) - final), net, vatAmount: cents(final - net),
      commissionPct, commission: cents(final * commissionPct / 100), monthly: !!d.monthly };
  }
  const zone = zoneOf(h.pickup), st = standOf(h.pickup);
  const cancelReason = h.outcome === "no_show" ? "Stranke ni bilo" : h.outcome === "cancelled_driver" ? pick(CANCEL) : h.outcome === "unprocessed" ? pick(NO_CAR) : null;
  const status = { completed: "completed", deleted: "deleted", no_show: "no_show", cancelled_driver: "cancelled", unprocessed: "cancelled" }[h.outcome];
  const phone = h.source === "phone" || h.source === "app" ? callerPhone() : null;
  const passenger = h.company || chance(0.25) ? `${pick(FIRST)} ${pick(LAST)}` : null;
  const requests = chance(0.08) ? [pick(ref.categories).name] : [];
  const deletedAt = h.outcome === "deleted" ? h.end + int(1, 48) * 3600e3 : null;
  histOut.write(line([
    h.id, iso(h.pickupAt ?? h.created), status, h.source, null, null, phone, null, null,
    h.company?.id ?? null, h.company?.name ?? null, passenger, h.company && chance(0.5) ? callerPhone() : null,
    weighted([[1, 70], [2, 20], [3, 7], [4, 3]]),
    h.pickup.t, h.pickup.lat.toFixed(6), h.pickup.lng.toFixed(6), h.dest.t, h.dest.lat.toFixed(6), h.dest.lng.toFixed(6),
    iso(h.pickupAt), km, routeMin, c.t.id, c.t.name, c.p.id, c.p.name, c.discount, !!h.company?.signature_required,
    c.estMin, c.estMax, money.final ?? null, money.finalKm ?? null, hasPrice ? money.waitMin : null,
    d?.id ?? null, d?.name ?? null, d?.number ?? null, d?.vehicleId ?? null, d?.registration ?? null,
    iso(d ? h.assigned : null), iso(hasPrice ? h.picked : null), iso(hasPrice ? h.end : null),
    iso(h.cancelled ?? null), h.cancelled ? user.id : null, h.cancelled ? user.name : null, cancelReason,
    chance(0.12) ? pick(NOTES) : null, pgArray(requests), user.id, user.name, iso(h.created),
    deletedAt ? user.id : null, deletedAt ? user.name : null, iso(deletedAt), archivedAt,
    d && h.source !== "street" ? Math.round(h.approach?.m ?? dist(h.start, h.pickup)) : null,
    hasPrice ? money.commissionPct : null, st?.id ?? null, st?.t ?? null, zone?.id ?? null, zone?.t ?? null,
    "{}", iso(h.callAnswered ?? null), money.commission ?? null, money.discountAmount ?? null, hasPrice ? money.monthly : null,
    money.full ?? null, money.net ?? null, money.vatAmount ?? null, hasPrice ? c.vat : null,
  ]));
  // track: 2 = on the way to the customer, 3 = with the customer, 0 = free again
  if (!d || h.noTrack) return;
  if (h.source !== "street") {
    const ap = h.approach ?? { pts: [h.start, h.pickup] };
    stand(d, h.start, 0, h.assigned - 60e3, h.assigned - 1, 0);
    drive(d, ap, h.assigned, h.apSec, 2, h.outcome === "cancelled_driver" ? h.cutShare : 1);
    if (h.outcome === "cancelled_driver") return;
    stand(d, h.pickup, along(prep(ap), 1).heading, h.arrive + 60e3, h.picked - 1, 2);
    if (h.outcome === "no_show") { pos(h.picked, d, h.pickup, 0, 0); return; }
  }
  drive(d, h.main, h.picked, h.mainSec, 3);
  const last = along(prep(h.main), 1);
  pos(h.end + 5e3, d, last, last.heading, 0);
  pos(h.end + 65e3, d, last, last.heading, 0);
});
histOut.end();

// ---------- 2. open rides (statuses ordered / assigning / assigned / picked_up) ----------
// Cars currently online in the live feed take them, so they show on the map; their track comes from the real feed.
console.error(`live: ${LIVE} rides`);
const byTitle = Object.fromEntries(drivers.map(d => [d.title, d]));
const historyBusyNow = new Set([...carBusy].filter(([, iv]) => iv.some(([, b]) => b > NOW - 600e3)).map(([t]) => t));
const onlineCars = (ref.online ?? []).filter(o => byTitle[o.title] && Number(o.status) >= 0 && !historyBusyNow.has(o.title)).map(o => ({ d: byTitle[o.title], at: { lat: +o.lat, lng: +o.lng } }));
const offline = drivers.filter(d => !onlineCars.some(o => o.d.id === d.id) && !historyBusyNow.has(d.title));
const live = [];
const plan = [["ordered", Math.round(LIVE * 0.31)], ["assigning", Math.round(LIVE * 0.14)], ["assigned", Math.round(LIVE * 0.26)]];
plan.push(["picked_up", LIVE - plan.reduce((s, p) => s + p[1], 0)]);
const usedCars = new Set();
function takeCar() {
  const o = onlineCars.find(c => !usedCars.has(c.d.id));
  if (o) { usedCars.add(o.d.id); return o; }
  const d = offline.find(x => !usedCars.has(x.id)); usedCars.add(d.id);
  return { d, at: pick(near) };
}
for (const [status, n] of plan) for (let k = 0; k < n; k++) {
  const r = { status, source: weighted([["phone", 75], ["app", 15], ["web", 10]]) };
  r.company = r.source === "web" || chance(0.12) ? pick(companies) : null;
  if (status === "ordered") {
    r.pickup = pick(near);
    r.created = NOW - int(10, 600) * 1000;
    if (k < 7) {   // pre-booked: two due now, the rest later
      r.pickupAt = k < 2 ? NOW + int(5, 12) * 60e3 : NOW + int(2, 30) * 3600e3;
      r.created = NOW - int(1, 20) * 3600e3; r.alert = 15;
    }
  } else {
    r.car = takeCar();
    if (status === "picked_up") { r.pickup = poiAround(r.car.at, 800, 4000); r.created = NOW - int(8, 25) * 60e3; }
    else { r.pickup = poiAround(r.car.at, 500, 3000); r.created = NOW - (status === "assigning" ? int(30, 120) : int(120, 600)) * 1000; }
    r.assigned = status === "assigning" ? NOW - int(5, 25) * 1000 : r.created + int(20, 90) * 1000;
    if (status === "picked_up") r.picked = Math.min(NOW - 60e3, r.assigned + int(4, 9) * 60e3);
  }
  r.dest = status === "picked_up" ? poiAround(r.car.at, 1500, 8000) : destinationFor(r.pickup);
  if (r.source === "phone") r.callAnswered = r.created - int(15, 60) * 1000;
  live.push(r);
}
await pool(live, 12, async r => {
  r.main = await route(r.pickup, r.dest);
  if (r.car) r.approach = await route(r.car.at, r.pickup);
});
live.sort((a, b) => a.created - b.created);
const ridesOut = out("rides.csv"), offersOut = out("offers.csv"), catOut = out("categories.csv");
const firstLiveId = HISTORY + 1;
live.forEach((r, i) => {
  r.id = firstLiveId + i;
  const km = cents((r.main?.m ?? dist(r.pickup, r.dest) * 1.3) / 1000), routeMin = Math.round((r.main?.s ?? km * 120) / 60);
  const c = commercial(r.company, r.pickupAt ?? r.created, km);
  const zone = zoneOf(r.pickup), st = standOf(r.pickup), d = r.car?.d;
  const phone = r.source === "phone" || r.source === "app" || r.company ? callerPhone() : null;
  ridesOut.write(line([
    r.id, r.status, r.source, r.company?.id ?? null, r.company || chance(0.3) ? `${pick(FIRST)} ${pick(LAST)}` : null, phone,
    weighted([[1, 70], [2, 20], [3, 7], [4, 3]]), r.pickup.t, r.pickup.lat.toFixed(6), r.pickup.lng.toFixed(6),
    r.dest.t, r.dest.lat.toFixed(6), r.dest.lng.toFixed(6), iso(r.pickupAt ?? null), km, routeMin,
    c.t.id, c.p.id, c.discount, !!r.company?.signature_required, c.estMin, c.estMax,
    d?.id ?? null, d?.vehicleId ?? null, iso(r.assigned ?? null), iso(r.picked ?? null),
    chance(0.15) ? pick(NOTES) : null, user.id, iso(r.created),
    d ? Math.round(r.approach?.m ?? dist(r.car.at, r.pickup)) : null, st?.id ?? null, zone?.id ?? null,
    r.alert ?? null, iso(r.callAnswered ?? null),
  ]));
  if (d) offersOut.write(line([r.id, d.id, d.vehicleId, iso(r.assigned),
    r.status === "assigning" ? null : iso(r.assigned + int(5, 20) * 1000), r.status === "assigning" ? null : "accepted"]));
  if (chance(0.1)) catOut.write(line([r.id, pick(ref.categories).id, user.id, iso(r.created)]));
});
ridesOut.end(); offersOut.end(); catOut.end();
posOut.end();
await new Promise(res => posOut.on("finish", res));
fs.writeFileSync(path.join(outDir, "days.txt"), [...days].sort().join("\n") + "\n");
fs.writeFileSync(path.join(outDir, "summary.json"), JSON.stringify({
  history: HISTORY, live: live.length, firstLiveId, positions: posRows, noCar,
  historyByStatus: H.reduce((m, h) => (m[h.outcome] = (m[h.outcome] ?? 0) + 1, m), {}),
  liveByStatus: live.reduce((m, r) => (m[r.status] = (m[r.status] ?? 0) + 1, m), {}),
  liveOnFeedCars: live.filter(r => r.car && onlineCars.some(o => o.d.id === r.car.d.id)).length,
}, null, 2));
console.error(fs.readFileSync(path.join(outDir, "summary.json"), "utf8"));

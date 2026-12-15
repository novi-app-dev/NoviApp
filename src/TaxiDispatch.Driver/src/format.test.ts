import { test } from "node:test";
import assert from "node:assert/strict";
import {
  airKm, byDistance, hexCorners, kmText, shortPlace, clock, countdownFraction, money, navigationUrl, noShowAllowed, parsePrice, periodRange, priceRange, routePoints, secondsLeft,
} from "./format.ts";

test("money per language", () => {
  assert.equal(money(24.5, "sl"), "24,50 €");
  assert.equal(money(1234.5, "de"), "1.234,50 €");
  assert.equal(money(24.5, "en"), "€24.50");
  assert.equal(money(null, "sl"), "–");
});

test("info price range", () => {
  assert.equal(priceRange(12, 15.5, "sl"), "12,00–15,50 €");
  assert.equal(priceRange(12, 12, "sl"), "12,00 €");
  assert.equal(priceRange(null, null, "sl"), null);
});

test("offer countdown", () => {
  const offered = "2026-12-14T10:00:00Z", expires = "2026-12-14T10:00:30Z";
  const now = Date.parse("2026-12-14T10:00:10.2Z");
  assert.equal(secondsLeft(expires, now), 20);
  assert.equal(secondsLeft(expires, Date.parse("2026-12-14T10:01:00Z")), 0);
  assert.equal(secondsLeft(null, now), null);
  assert.ok(Math.abs(countdownFraction(offered, expires, now) - 19.8 / 30) < 1e-9);
  assert.equal(countdownFraction(offered, null, now), 1);
});

test("waiting clock and no-show rule", () => {
  assert.equal(clock(65), "1:05");
  const arrived = "2026-12-14T10:00:00Z";
  assert.equal(noShowAllowed(arrived, Date.parse("2026-12-14T10:04:59Z")), false);
  assert.equal(noShowAllowed(arrived, Date.parse("2026-12-14T10:05:00Z")), true);
  assert.equal(noShowAllowed(null, Date.now()), false);
});

test("earnings periods", () => {
  const thu = new Date(2026, 11, 17); // Thursday 17 Dec 2026
  assert.deepEqual(periodRange("today", thu), { from: "2026-12-17", to: "2026-12-17" });
  assert.deepEqual(periodRange("week", thu), { from: "2026-12-14", to: "2026-12-17" });
  assert.deepEqual(periodRange("month", thu), { from: "2026-12-01", to: "2026-12-17" });
  const sun = new Date(2026, 11, 20);
  assert.equal(periodRange("week", sun).from, "2026-12-14");
});

test("typed price", () => {
  assert.equal(parsePrice("24,5"), 24.5);
  assert.equal(parsePrice(" 24.50 € "), 24.5);
  assert.equal(parsePrice("abc"), null);
  assert.equal(parsePrice("1,234"), null);
  assert.equal(parsePrice(""), null);
});

test("short place names", () => {
  assert.equal(shortPlace("16, Sitarjevška cesta, Zagorica, Litija, Upravna enota Litija, 1270, Slovenija"), "Sitarjevška cesta 16, Zagorica");
  assert.equal(shortPlace("Litija, Upravna enota Litija, Slovenija"), "Litija");
  assert.equal(shortPlace("Letališče Jožeta Pučnika", true), "Letališče Jožeta Pučnika");
  assert.equal(shortPlace("Trg, Ljubljana"), "Trg, Ljubljana");
});

test("route points and navigation links", () => {
  assert.equal(routePoints([{ lat: 46.1, lng: 14.5 }, null, { lat: 46.2, lng: null }, { lat: 46.3, lng: 14.6 }]),
    "46.100000,14.500000;46.300000,14.600000");
  assert.equal(routePoints([{ lat: 46.1, lng: 14.5 }]), null);
  assert.equal(navigationUrl("waze", 46.1, 14.5), "https://waze.com/ul?ll=46.1,14.5&navigate=yes");
  assert.ok(navigationUrl("google", 46.1, 14.5).includes("destination=46.1,14.5"));
});

test("air distance, distance text and nearest first", () => {
  const ljubljana = { lat: 46.0569, lng: 14.5058 }, maribor = { lat: 46.5547, lng: 15.6459 };
  assert.ok(Math.abs(airKm(ljubljana, maribor) - 102) < 2);
  assert.equal(kmText(0.84, "sl"), "850 m");
  assert.equal(kmText(2.34, "sl"), "2,3 km");
  assert.equal(kmText(2.34, "en"), "2.3 km");
  assert.equal(kmText(12.6, "de"), "13 km");
  const items = [{ id: "far", center: maribor }, { id: "none", center: null }, { id: "near", center: { lat: 46.06, lng: 14.51 } }];
  assert.deepEqual(byDistance(items, ljubljana).map(x => x.id), ["near", "far", "none"]);
});

test("heat map hexagon corners lie one corner-distance from the centre", () => {
  const c = { lat: 46.05, lng: 14.5 };
  const corners = hexCorners(c.lat, c.lng, 500, 46);
  assert.equal(corners.length, 6);
  for (const [lat, lng] of corners) assert.ok(Math.abs(airKm(c, { lat, lng }) * 1000 - 500 / Math.sqrt(3)) < 2);
  // across the flat sides: corner 0 (-30°) and corner 4 (210°) are level with each other, 500 m apart
  assert.ok(Math.abs(airKm({ lat: corners[0][0], lng: corners[0][1] }, { lat: corners[4][0], lng: corners[4][1] }) * 1000 - 500) < 2);
});


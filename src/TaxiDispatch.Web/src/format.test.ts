import { describe, expect, it } from "vitest";
import type { Ride } from "./api/types";
import { docLabel, inPrebookList, isPrebookDue, isUpcomingPrebooking } from "./format";
import { setDictionaryForTests } from "./i18n";
import sl from "./i18n/sl";
import { matches } from "./components/RideBoard";
import { documentState } from "./admin/DocumentsTable";

const NOW = new Date("2026-11-17T10:00:00Z").getTime();
const min = (m: number) => new Date(NOW + m * 60000).toISOString();

const ride = (over: Partial<Ride> = {}): Ride => ({
  id: 42, status: "Ordered", source: "Phone", callId: null, callAnsweredAt: null, phoneNumberId: null, clientId: null, client: null,
  companyId: null, company: "Hotel Union", passengerName: "Ana Kos", passengerPhone: "+38641123456", passengers: 1,
  pickupAddress: "Prešernov trg 1, Ljubljana", pickupLat: null, pickupLng: null, destinationAddress: "Letališče Brnik",
  destinationLat: null, destinationLng: null, pickupAt: null, routeDistanceKm: null, routeDurationMin: null, tariffId: 1,
  tariff: "City", paymentTypeId: null, paymentType: null, discountPercent: null, signatureRequired: false,
  prebookAlertMinutes: null, estimatedPriceMin: null, estimatedPriceMax: null, finalPrice: null, finalDistanceKm: null, waitMinutes: null,
  zoneId: 6, zone: "CENTER - J", standId: 6, stand: "S - TRG OF",
  driverId: null, driver: "Janez Novak", driverNumber: "7", vehicleId: null, vehicle: "LJAB123", assignedAt: null,
  pickedUpAt: null, completedAt: null, cancelledAt: null, cancelReason: null, note: "ring twice",
  specialRequests: [{ id: 1, typeId: 2, type: "Vehicle", name: "Station wagon", description: null }],
  createdById: 1, createdAt: min(-5), stops: [], ...over,
});

describe("pre-booked rides", () => {
  it("wait in the Pre-booked list until a car is assigned or the pickup time passes", () => {
    expect(inPrebookList(ride({ pickupAt: min(120) }), NOW)).toBe(true);
    expect(inPrebookList(ride({ pickupAt: min(5) }), NOW)).toBe(true);
    expect(inPrebookList(ride({ pickupAt: min(120), status: "Assigned" }), NOW)).toBe(false);
    expect(inPrebookList(ride({ pickupAt: min(-1) }), NOW)).toBe(false);
    expect(inPrebookList(ride({ pickupAt: null }), NOW)).toBe(false);
  });
  it("turn red at their own send-ahead minutes (15 when none saved)", () => {
    expect(isPrebookDue(ride({ pickupAt: min(20), prebookAlertMinutes: 30 }), NOW)).toBe(true);
    expect(isPrebookDue(ride({ pickupAt: min(40), prebookAlertMinutes: 30 }), NOW)).toBe(false);
    expect(isPrebookDue(ride({ pickupAt: min(14), prebookAlertMinutes: null }), NOW)).toBe(true);
    expect(isPrebookDue(ride({ pickupAt: min(16), prebookAlertMinutes: null }), NOW)).toBe(false);
  });
  it("stay off the map / nearest cars until then, also when already assigned", () => {
    expect(isUpcomingPrebooking(ride({ pickupAt: min(120), status: "Assigned", prebookAlertMinutes: 45 }), NOW)).toBe(true);
    expect(isUpcomingPrebooking(ride({ pickupAt: min(40), prebookAlertMinutes: 45 }), NOW)).toBe(false);
    expect(isUpcomingPrebooking(ride({ pickupAt: min(120), status: "PickedUp" }), NOW)).toBe(false);
  });
  it("work the same when the screen is not in English (status values are not translated)", () => {
    setDictionaryForTests("sl", sl);
    try { expect(inPrebookList(ride({ pickupAt: min(120) }), NOW)).toBe(true); }
    finally { setDictionaryForTests("en", {}); }
  });
});

describe("board search (matches)", () => {
  it("needs every word somewhere in the ride", () => {
    expect(matches(ride(), "union brnik")).toBe(true);
    expect(matches(ride(), "union vienna")).toBe(false);
    expect(matches(ride(), "#42")).toBe(true);
    expect(matches(ride(), "station")).toBe(true);
    expect(matches(ride(), "center")).toBe(true);   // zone
    expect(matches(ride(), "trg of")).toBe(true);   // stand
    expect(matches(ride(), "")).toBe(true);
  });
  it("finds extra stop addresses", () => {
    const r = ride({ stops: [{ address: "Petrol, Dunajska 128", lat: null, lng: null }] });
    expect(matches(r, "dunajska")).toBe(true);
    expect(matches(ride(), "dunajska")).toBe(false);
  });
  it("finds the phone in local or international form", () => {
    expect(matches(ride(), "041 123 456")).toBe(true);
    expect(matches(ride(), "+386 41 123")).toBe(true);
    expect(matches(ride(), "031 999")).toBe(false);
  });
});

describe("documentState", () => {
  const now = new Date("2026-11-17T12:00:00");
  it("expired, soon (within the warning days) or ok", () => {
    expect(documentState("2026-11-16", 30, now)).toBe("expired");
    expect(documentState("2026-11-17", 30, now)).toBe("soon"); // valid until the end of today
    expect(documentState("2026-12-10", 30, now)).toBe("soon");
    expect(documentState("2026-12-10", 10, now)).toBe("ok");
    expect(documentState("2027-06-01", 30, now)).toBe("ok");
  });
});

describe("docLabel", () => {
  it("names document types", () => {
    expect(docLabel("TaxiPermit")).toBe("taxi permit");
    expect(docLabel("Unknown")).toBe("Unknown");
  });
});

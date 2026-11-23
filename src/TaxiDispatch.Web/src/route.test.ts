import { describe, expect, it } from "vitest";
import { metres, positionAt, routeStats, statusName, statusSegments, type RoutePoint } from "./route";

const T0 = new Date("2026-11-19T08:00:00Z").getTime();
const p = (min: number, lat: number, lng: number, status = 0): RoutePoint =>
  ({ at: new Date(T0 + min * 60000).toISOString(), lat, lng, status, heading: 0 });

describe("route helpers", () => {
  it("measures distance in metres", () => {
    // 0.001° latitude ≈ 111 m
    expect(Math.round(metres({ lat: 46, lng: 14.5 }, { lat: 46.001, lng: 14.5 }))).toBe(111);
  });

  it("finds stops of at least 5 minutes within 50 m and adds up the distance", () => {
    const pts = [
      p(0, 46.0, 14.5), p(2, 46.01, 14.5),                        // driving ~1.1 km
      p(3, 46.02, 14.5), p(6, 46.0201, 14.5), p(10, 46.0202, 14.5), // 7 min standing (within ~22 m)
      p(11, 46.03, 14.5),
      p(12, 46.04, 14.5), p(15, 46.0401, 14.5),                    // only 3 min → not a stop
    ];
    const s = routeStats(pts);
    expect(s.stops).toHaveLength(1);
    expect(s.stops[0]).toMatchObject({ minutes: 7, lat: 46.02 });
    expect(s.km).toBeCloseTo(4.5, 0);
    expect(s.from).toBe(pts[0].at);
    expect(s.to).toBe(pts.at(-1)!.at);
    expect(routeStats([])).toEqual({ km: 0, stops: [], from: null, to: null });
  });

  it("splits the line where the status changes, without gaps", () => {
    const segs = statusSegments([p(0, 46, 14, 0), p(1, 46.1, 14, 0), p(2, 46.2, 14, 2), p(3, 46.3, 14, 3), p(4, 46.4, 14, 3)]);
    expect(segs.map(s => s.status)).toEqual(["free", "to_customer", "with_customer"]);
    expect(segs[0].path.at(-1)).toEqual(segs[1].path[0]);
    expect(segs[1].path.at(-1)).toEqual(segs[2].path[0]);
    expect(statusName(-1)).toBe("offline");
    expect(statusName(9)).toBe("unknown");
  });

  it("places the car between saved points by time", () => {
    const pts = [p(0, 46.0, 14.0), p(10, 46.1, 14.2, 2)];
    expect(positionAt(pts, T0 + 5 * 60000)).toMatchObject({ lat: 46.05, lng: 14.1, status: 0 });
    expect(positionAt(pts, T0 - 1000)).toMatchObject({ lat: 46.0 });
    expect(positionAt(pts, T0 + 99 * 60000)).toMatchObject({ lat: 46.1, status: 2 });
    expect(positionAt([], T0)).toBeNull();
  });
});

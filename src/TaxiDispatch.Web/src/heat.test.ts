import { describe, expect, it } from "vitest";
import { hexCorners } from "./heat";

const metres = (a: [number, number], b: [number, number]) =>
  Math.hypot((a[0] - b[0]) * 110574, (a[1] - b[1]) * 111320 * Math.cos(46 * Math.PI / 180));

describe("hexCorners", () => {
  it("builds a 500 m pointy-top hexagon around the centre", () => {
    const c: [number, number] = [46.05, 14.5];
    const corners = hexCorners(c[0], c[1], 500, 46);
    expect(corners).toHaveLength(6);
    for (const p of corners) expect(metres(c, p)).toBeCloseTo(500 / Math.sqrt(3), 0);
    expect(metres(corners[0], corners[4])).toBeCloseTo(500, 0);   // across the flat sides
  });
});

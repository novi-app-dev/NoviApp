import { describe, expect, it } from "vitest";
import { areaMatches, labelledStands } from "./standLabels";

const stands = (n: number, busy: number) => Array.from({ length: n }, (_, i) => ({ id: i, cars: i < busy ? 1 : 0 }));
const hasCars = (s: { cars: number }) => s.cars > 0;

describe("labelledStands", () => {
  it("labels every stand in view while they are few", () => {
    expect(labelledStands(stands(30, 0), hasCars)).toHaveLength(30);
  });
  it("labels only stands with cars when too many are in view", () => {
    const shown = labelledStands(stands(372, 12), hasCars);
    expect(shown).toHaveLength(12);
    expect(shown.every(hasCars)).toBe(true);
  });
  it("labels none when even the busy stands are too many", () => {
    expect(labelledStands(stands(372, 31), hasCars)).toEqual([]);
  });
});

describe("areaMatches", () => {
  it("ignores case and accents, needs every word", () => {
    expect(areaMatches("1., Kärntner Ring 3-5", "karntner")).toBe(true);
    expect(areaMatches("1., Kärntner Ring 3-5", "KÄRNTNER ring")).toBe(true);
    expect(areaMatches("1., Kärntner Ring 3-5", "ring opern")).toBe(false);
    expect(areaMatches("Straße 5", "strasse")).toBe(true);
    expect(areaMatches("S - BTC", "")).toBe(true);
  });
});

import { describe, expect, it } from "vitest";
import { DEFAULT_TAB_ORDER, effectiveTabOrder, nextStop } from "./tabOrder";

const ORDER = ["pickup", "destination", "note", "company", "submit"];
const all = () => true;

describe("effectiveTabOrder", () => {
  it("uses the setting, dropping unknown keys", () => {
    expect(effectiveTabOrder(["pickup", "nope", "submit"])).toEqual(["pickup", "submit"]);
  });
  it("falls back to every field as laid out", () => {
    expect(effectiveTabOrder(null)).toEqual(DEFAULT_TAB_ORDER);
    expect(effectiveTabOrder(["nope"])).toEqual(DEFAULT_TAB_ORDER);
    expect(DEFAULT_TAB_ORDER[0]).toBe("phone");
  });
});

describe("nextStop", () => {
  it("goes forward and back through the configured fields, wrapping around", () => {
    expect(nextStop(ORDER, all, "pickup", false)).toBe("destination");
    expect(nextStop(ORDER, all, "company", false)).toBe("submit");
    expect(nextStop(ORDER, all, "submit", false)).toBe("pickup");
    expect(nextStop(ORDER, all, "pickup", true)).toBe("submit");
  });
  it("skips fields that are not on screen", () => {
    expect(nextStop(ORDER, k => k !== "note", "destination", false)).toBe("company");
  });
  it("from a field outside the order: continues at the first configured field after it", () => {
    // e.g. the phone (not configured) was clicked; pickup follows it on the page
    expect(nextStop(ORDER, all, null, false, "pickup")).toBe("pickup");
    expect(nextStop(ORDER, all, null, true, "destination")).toBe("pickup");
    expect(nextStop(ORDER, all, null, false, null)).toBe("pickup");
  });
});

import { suggestionReason } from "./format";
describe("suggestionReason", () => {
  const s = (source: Parameters<typeof suggestionReason>[0]["source"], area: string | null = null, queuePosition: number | null = null) =>
    suggestionReason({ car: null, source, area, queuePosition });
  it("says where the car was found", () => {
    expect(s("Stand", "S - BTC", 1)).toBe("1st in line at S - BTC");
    expect(s("Stand", "S - BTC", 2)).toBe("2nd in line at S - BTC");
    expect(s("BackupStand", "S - CENTER 1", 3)).toBe("3rd in line at backup stand S - CENTER 1");
    expect(s("Zone", "BEŽIGRAD")).toBe("in zone BEŽIGRAD");
    expect(s("BackupZone", "ŠIŠKA")).toBe("in backup zone ŠIŠKA");
    expect(s("Nearest")).toBe("nearest free car");
    expect(s("None")).toBe("no free car with a driver");
  });
});

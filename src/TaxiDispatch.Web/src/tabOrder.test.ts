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

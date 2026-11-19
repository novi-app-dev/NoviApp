import { afterEach, describe, expect, it } from "vitest";
import { setDictionaryForTests, t } from "./index";
import en from "./en";
import sl from "./sl";
import de from "./de";
import sr from "./sr";

afterEach(() => setDictionaryForTests("en", {}, en));

describe("t", () => {
  it("falls back to the English text and fills placeholders", () => {
    setDictionaryForTests("en", {}, en);
    expect(t("New order")).toBe("New order");
    expect(t("Ride #{id}", { id: 42 })).toBe("Ride #42");
    expect(t("{n} calls", { n: 1 })).toBe("1 call");
    expect(t("{n} calls", { n: 3 })).toBe("3 calls");
  });

  it("uses the language's plural rules", () => {
    setDictionaryForTests("sl", sl, en);
    expect(t("{n} rides", { n: 1 })).toBe("1 vožnja");
    expect(t("{n} rides", { n: 2 })).toBe("2 vožnji");
    expect(t("{n} rides", { n: 3 })).toBe("3 vožnje");
    expect(t("{n} rides", { n: 5 })).toBe("5 voženj");
    expect(t("{n} rides", { n: 101 })).toBe("101 vožnja");

    setDictionaryForTests("sr", sr, en);
    expect(t("{n} rides", { n: 21 })).toBe("21 vožnja");
    expect(t("{n} rides", { n: 22 })).toBe("22 vožnje");
    expect(t("{n} rides", { n: 12 })).toBe("12 vožnji");

    setDictionaryForTests("de", de, en);
    expect(t("{n} rides", { n: 1 })).toBe("1 Fahrt");
    expect(t("{n} rides", { n: 7 })).toBe("7 Fahrten");
  });

  it("translates and keeps unknown texts as they are", () => {
    setDictionaryForTests("de", de, en);
    expect(t("New order")).toBe("Neue Bestellung");
    expect(t("Edit ride #{id}", { id: 7 })).toBe("Fahrt #7 bearbeiten");
    expect(t("S - BTC")).toBe("S - BTC");
  });
});

describe("dictionaries", () => {
  const keys = (d: object) => Object.keys(d).sort();
  it("have the same texts in every language", () => {
    expect(keys(de)).toEqual(keys(sl));
    expect(keys(sr)).toEqual(keys(sl));
  });

  it("keep every placeholder of the English text", () => {
    const vars = (s: string) => [...s.matchAll(/\{(\w+)\}/g)].map(m => m[1]).filter(v => v !== "n").sort().join();
    for (const d of [sl, de, sr])
      for (const [key, value] of Object.entries(d)) {
        const forms = typeof value === "string" ? [value] : Object.values(value);
        for (const f of forms) expect(vars(f), `${key} → ${f}`).toBe(vars(key));
      }
  });
});

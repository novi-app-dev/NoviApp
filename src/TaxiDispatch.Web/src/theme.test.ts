import { describe, expect, it } from "vitest";
import { effectiveTheme, isDarkBackground, isTheme } from "./theme";

describe("effectiveTheme", () => {
  it("the user's own pick wins", () => expect(effectiveTheme("dark", "taxi")).toBe("dark"));
  it("no pick = the installation's default", () => expect(effectiveTheme(null, "taxi")).toBe("taxi"));
  it("unknown values fall back to light", () => {
    expect(effectiveTheme("pink", "purple")).toBe("light");
    expect(isTheme("contrast")).toBe(true);
    expect(isTheme("")).toBe(false);
  });
});

describe("isDarkBackground", () => {
  it("headers are dark in the dark and taxi themes, pages only in dark", () => {
    expect(isDarkBackground("dark", "header")).toBe(true);
    expect(isDarkBackground("taxi", "header")).toBe(true);
    expect(isDarkBackground("taxi", "page")).toBe(false);
    expect(isDarkBackground("dark", "page")).toBe(true);
    expect(isDarkBackground("light", "header")).toBe(false);
    expect(isDarkBackground("contrast", "header")).toBe(false);
  });
});

import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

// Every language has the same keys with the same {placeholders} (read as text: i18n.ts imports the secure store).
const source = readFileSync(new URL("./i18n.ts", import.meta.url), "utf8");

function dictionary(name: string): Map<string, string> {
  const block = source.split(`const ${name}: Dict = {`)[1].split("\n};")[0];
  const pairs = [...block.matchAll(/"((?:[^"\\]|\\.)*)":\s*\n?\s*"((?:[^"\\]|\\.)*)"/g)];
  return new Map(pairs.map(m => [m[1], m[2]]));
}

const holders = (s: string) => [...s.matchAll(/\{\w+\}/g)].map(m => m[0]).sort().join();

test("sl, de and sr have the same keys and placeholders", () => {
  const sl = dictionary("sl");
  assert.ok(sl.size > 80);
  for (const name of ["de", "sr"]) {
    const other = dictionary(name);
    assert.deepEqual([...other.keys()].sort(), [...sl.keys()].sort(), name);
    for (const [key, text] of other) assert.equal(holders(text), holders(key), `${name}: ${key}`);
  }
  for (const [key, text] of sl) assert.equal(holders(text), holders(key), `sl: ${key}`);
});

test("every t(\"…\") text in the screens is translated", () => {
  const sl = dictionary("sl");
  const files = ["app/index.tsx", "app/login.tsx", "app/car.tsx", "app/home.tsx", "app/messages.tsx", "app/earnings.tsx", "app/stands.tsx",
    "app/menu.tsx", "components/OfferCard.tsx", "components/RidePanel.tsx", "components/FinishSheet.tsx", "components/DestinationPicker.tsx", "location.ts"];
  const missing: string[] = [];
  for (const f of files) {
    const text = readFileSync(new URL(`./${f}`, import.meta.url), "utf8");
    for (const m of text.matchAll(/\bt\(\s*"((?:[^"\\]|\\.)*)"/g)) if (!sl.has(m[1])) missing.push(`${f}: ${m[1]}`);
  }
  assert.deepEqual(missing, []);
});

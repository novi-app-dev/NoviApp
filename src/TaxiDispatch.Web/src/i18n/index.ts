// Screen languages. English is the source text and the default; Slovenian, German and Serbian (Latin) come from the
// dictionaries next to this file, keyed by the English text. The user's language is saved on their account
// (PUT /api/auth/language) and in localStorage, so both windows (call center + map) use it.

export type Lang = "en" | "sl" | "de" | "sr";

/** Languages offered, with their own names. */
export const LANGUAGES: [Lang, string][] = [
  ["en", "English"],
  ["sl", "Slovenščina"],
  ["de", "Deutsch"],
  ["sr", "Srpski"],
];

/** Locale for dates and numbers per language. */
export const LOCALE: Record<Lang, string> = { en: "en-GB", sl: "sl-SI", de: "de-DE", sr: "sr-Latn-RS" };

/** A text with plural forms, picked by Intl.PluralRules for the language ({n} is the count). */
export interface Plural { one?: string; two?: string; few?: string; many?: string; other: string }
export type Dictionary = Record<string, string | Plural>;

const LANG_KEY = "taxi.lang";
const isLang = (v: unknown): v is Lang => v === "en" || v === "sl" || v === "de" || v === "sr";

function initialLang(): Lang {
  try {
    const saved = localStorage.getItem(LANG_KEY);
    if (isLang(saved)) return saved;
  } catch { /* storage blocked */ }
  // the login token carries the account's language (claim "lang")
  try {
    const token = sessionStorage.getItem("taxi.token");
    const claim = token ? JSON.parse(atob(token.split(".")[1].replace(/-/g, "+").replace(/_/g, "/"))).lang : null;
    if (isLang(claim)) return claim;
  } catch { /* no token */ }
  return "en";
}

let lang: Lang = initialLang();
let dict: Dictionary = {};
// English plural forms (the English key is the "other" form)
let enPlurals: Dictionary = {};

export const currentLang = () => lang;
export const locale = () => LOCALE[lang];

/** Loads the dictionary of the current language; call once before the first render. */
export async function loadLanguage(): Promise<void> {
  enPlurals = (await import("./en")).default;
  dict = lang === "sl" ? (await import("./sl")).default
    : lang === "de" ? (await import("./de")).default
    : lang === "sr" ? (await import("./sr")).default
    : {};
}

/** For tests: use a dictionary without loading files. */
export function setDictionaryForTests(l: Lang, d: Dictionary, en: Dictionary = {}) { lang = l; dict = d; enPlurals = en; }

/**
 * The English text in the user's language. {name} placeholders are filled from vars; a text with plural forms
 * chooses by vars.n.
 */
export function t(text: string, vars?: Record<string, string | number | null | undefined>): string {
  const entry = dict[text] ?? enPlurals[text] ?? text;
  let s: string;
  if (typeof entry === "string") s = entry;
  else {
    const n = Number(vars?.n ?? 0);
    const form = new Intl.PluralRules(LOCALE[lang]).select(n) as keyof Plural;
    s = entry[form] ?? entry.other;
  }
  if (vars) s = s.replace(/\{(\w+)\}/g, (m, k: string) => (vars[k] == null ? m : String(vars[k])));
  return s;
}

/** Remembers the language here (and for the other window) and reloads so every text switches. */
export function rememberLanguage(l: Lang, reload = true) {
  try { localStorage.setItem(LANG_KEY, l); } catch { /* storage blocked */ }
  if (reload && l !== lang) location.reload();
}

/** The other window changed the language: follow it. */
export function followOtherWindow() {
  window.addEventListener("storage", e => { if (e.key === LANG_KEY && isLang(e.newValue) && e.newValue !== lang) location.reload(); });
}

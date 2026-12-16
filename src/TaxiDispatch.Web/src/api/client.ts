// Fetch wrapper: JWT from sessionStorage (same key as /map), renewed silently via the refresh cookie, ProblemDetails → ApiError.
import { send } from "../sync";
import { currentLang, t } from "../i18n";
import { rememberUserTheme } from "../theme";

const TOKEN_KEY = "taxi.token";

function readToken(): string | null {
  try { return sessionStorage.getItem(TOKEN_KEY); } catch { return null; }
}

let token = readToken();
const listeners = new Set<() => void>();

/** Seconds since 1970 when the token runs out (JWT "exp"); 0 when unreadable. */
export function tokenExpiry(value: string | null): number {
  if (!value) return 0;
  try {
    const p = JSON.parse(atob(value.split(".")[1].replace(/-/g, "+").replace(/_/g, "/")));
    return typeof p.exp === "number" ? p.exp : 0;
  } catch { return 0; }
}

// --- silent renewal: the access token lives 15 min, the HttpOnly refresh cookie (12 h idle) gets a new one ---
let refreshing: Promise<string | null> | null = null;
let renewTimer: ReturnType<typeof setTimeout> | undefined;

/** One refresh at a time per window; resolves to the new token, or null when the login has ended. */
function refreshToken(): Promise<string | null> {
  refreshing ??= (async () => {
    try {
      const res = await fetch("/api/auth/refresh", { method: "POST", headers: { "Accept-Language": currentLang() } });
      if (!res.ok) return null;
      const body = await res.json() as { token: string; user?: { theme?: string | null } };
      auth.set(body.token);
      if (body.user) rememberUserTheme(body.user.theme); // the account's theme (changed on another computer)
      return body.token;
    } catch {
      return null; // API not reachable: keep the token, the next call tries again
    } finally {
      refreshing = null;
    }
  })();
  return refreshing;
}

/** Renews about a minute before expiry; the random part keeps the call center and map window from colliding. */
function scheduleRenewal() {
  clearTimeout(renewTimer);
  const exp = tokenExpiry(token);
  if (!exp) return;
  const ms = Math.max(5_000, exp * 1000 - Date.now() - 60_000 - Math.random() * 20_000);
  renewTimer = setTimeout(() => { void refreshToken(); }, ms);
}

export const auth = {
  get token() { return token; },
  /** Logs in / out here and, unless the change came from it, in the other window (call center ⇄ map). */
  set(value: string | null, fromOtherWindow = false) {
    if (value === token) return;
    token = value;
    try { value ? sessionStorage.setItem(TOKEN_KEY, value) : sessionStorage.removeItem(TOKEN_KEY); } catch { /* private mode */ }
    if (!fromOtherWindow) send({ type: "token", token: value });
    scheduleRenewal();
    listeners.forEach(l => l());
  },
  /** Logout button: ends the login on the server (refresh cookie) and in both windows. */
  async logout() {
    try { await fetch("/api/auth/logout", { method: "POST" }); } catch { /* offline: the cookie runs out by itself */ }
    auth.set(null);
  },
  /** At start-up without a token (new tab, reload after the token was lost): reuse a login that is still alive. */
  async restore() {
    if (!token || tokenExpiry(token) * 1000 < Date.now()) await refreshToken();
    else scheduleRenewal();
  },
  /** A token that is good for at least another 30 s (the live connection asks for one when it (re)connects). */
  async fresh(): Promise<string> {
    if (token && tokenExpiry(token) * 1000 - Date.now() < 30_000) await refreshToken();
    return token ?? "";
  },
  subscribe(l: () => void) { listeners.add(l); return () => { listeners.delete(l); }; },
  /** Username and roles from the token payload (display only; the API checks them). */
  user(): { name: string; roles: string[] } | null {
    if (!token) return null;
    try {
      const p = JSON.parse(atob(token.split(".")[1].replace(/-/g, "+").replace(/_/g, "/")));
      const roles = p.role == null ? [] : Array.isArray(p.role) ? p.role : [p.role];
      return { name: p.username ?? p.unique_name ?? p.sub ?? "?", roles };
    } catch { return null; }
  },
};

export class ApiError extends Error {
  constructor(public status: number, message: string) { super(message); }
}

/**
 * fetch with the login token. A 401 first tries the refresh cookie and repeats the request once with the new token;
 * only when the login has really ended does it log out (both windows).
 */
async function authedFetch(path: string, init?: RequestInit, anonymous = false): Promise<Response> {
  const run = async () => {
    const headers: Record<string, string> = { ...(init?.headers as Record<string, string> | undefined), "Accept-Language": currentLang() };
    if (token && !anonymous) headers.Authorization = "Bearer " + token;
    try {
      return await fetch(path, { ...init, headers });
    } catch {
      throw new ApiError(0, t("API not reachable"));
    }
  };
  let res = await run();
  if (res.status !== 401 || anonymous) return res;
  if (await refreshToken()) res = await run();
  if (res.status === 401) {
    auth.set(null);
    throw new ApiError(401, t("Logged out"));
  }
  return res;
}

export async function api<T>(path: string, init?: { method?: string; body?: unknown; anonymous?: boolean }): Promise<T> {
  const res = await authedFetch(path, {
    method: init?.method ?? "GET",
    headers: init?.body !== undefined ? { "Content-Type": "application/json" } : undefined,
    body: init?.body === undefined ? undefined : JSON.stringify(init.body),
  }, init?.anonymous);
  if (!res.ok) throw new ApiError(res.status, await problemText(res));
  if (res.status === 204) return undefined as T;
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

/** ProblemDetails title, plus validation messages when there are any. */
async function problemText(res: Response): Promise<string> {
  try {
    const p = await res.json();
    const errors = p.errors ? Object.values(p.errors as Record<string, string[]>).flat() : [];
    return [p.title, ...errors].filter(Boolean).join(" – ") || t("Error {status}", { status: res.status });
  } catch {
    return t("Error {status}", { status: res.status });
  }
}

export const q = (params: Record<string, string | number | boolean | null | undefined>) =>
  new URLSearchParams(Object.entries(params).filter(([, v]) => v != null && v !== "").map(([k, v]) => [k, String(v)])).toString();

/** Downloads a file from the API (with the login token) and saves it under the server's or the given file name. */
export async function download(path: string, fallbackName: string): Promise<void> {
  const res = await authedFetch(path);
  if (!res.ok) throw new ApiError(res.status, await problemText(res));
  const name = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(res.headers.get("Content-Disposition") ?? "")?.[1];
  const url = URL.createObjectURL(await res.blob());
  const a = document.createElement("a");
  a.href = url;
  a.download = name ? decodeURIComponent(name) : fallbackName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10000);
}

/** A binary resource (e.g. a photo) with the login token; null when the API says 404. */
export async function fetchBlob(path: string): Promise<Blob | null> {
  const res = await authedFetch(path);
  if (res.status === 404) return null;
  if (!res.ok) throw new ApiError(res.status, await problemText(res));
  return res.blob();
}

/** Sends one file as multipart field "file". */
export async function uploadFile(path: string, file: File, method = "PUT"): Promise<void> {
  const form = new FormData();
  form.append("file", file);
  const res = await authedFetch(path, { method, body: form });
  if (!res.ok) throw new ApiError(res.status, await problemText(res));
}

// Fetch wrapper: JWT from sessionStorage (same key as /map), ProblemDetails → ApiError, 401 → back to login.
import { send } from "../sync";
import { currentLang, t } from "../i18n";

const TOKEN_KEY = "taxi.token";

function readToken(): string | null {
  try { return sessionStorage.getItem(TOKEN_KEY); } catch { return null; }
}

let token = readToken();
const listeners = new Set<() => void>();

export const auth = {
  get token() { return token; },
  /** Logs in / out here and, unless the change came from it, in the other window (call center ⇄ map). */
  set(value: string | null, fromOtherWindow = false) {
    if (value === token) return;
    token = value;
    try { value ? sessionStorage.setItem(TOKEN_KEY, value) : sessionStorage.removeItem(TOKEN_KEY); } catch { /* private mode */ }
    if (!fromOtherWindow) send({ type: "token", token: value });
    listeners.forEach(l => l());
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

export async function api<T>(path: string, init?: { method?: string; body?: unknown; anonymous?: boolean }): Promise<T> {
  const headers: Record<string, string> = {};
  if (init?.body !== undefined) headers["Content-Type"] = "application/json";
  if (token && !init?.anonymous) headers.Authorization = "Bearer " + token;
  headers["Accept-Language"] = currentLang();

  let res: Response;
  try {
    res = await fetch(path, {
      method: init?.method ?? "GET",
      headers,
      body: init?.body === undefined ? undefined : JSON.stringify(init.body),
    });
  } catch {
    throw new ApiError(0, t("API not reachable"));
  }

  if (res.status === 401 && !init?.anonymous) {
    auth.set(null);
    throw new ApiError(401, t("Logged out"));
  }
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
  let res: Response;
  try {
    res = await fetch(path, { headers: { ...(token ? { Authorization: "Bearer " + token } : {}), "Accept-Language": currentLang() } });
  } catch {
    throw new ApiError(0, t("API not reachable"));
  }
  if (res.status === 401) { auth.set(null); throw new ApiError(401, t("Logged out")); }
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

async function authedFetch(path: string, init?: RequestInit): Promise<Response> {
  let res: Response;
  try {
    res = await fetch(path, { ...init, headers: { ...(token ? { Authorization: "Bearer " + token } : {}), "Accept-Language": currentLang() } });
  } catch {
    throw new ApiError(0, t("API not reachable"));
  }
  if (res.status === 401) { auth.set(null); throw new ApiError(401, t("Logged out")); }
  return res;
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

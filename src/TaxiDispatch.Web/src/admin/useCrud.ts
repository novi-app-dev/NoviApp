import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, auth } from "../api/client";
import { useToast } from "../components/Toast";
import { STAFF_ROLES } from "../partnerRoles";

/** Write levels as in the API's policies (Infrastructure/Policies.cs). */
export type Level = "staff" | "supervisor" | "admin";

export function can(level: Level) {
  const roles = auth.user()?.roles ?? [];
  if (level === "admin") return roles.includes("Administrator");
  if (level === "supervisor") return roles.includes("Administrator") || roles.includes("Supervisor");
  return roles.some(r => STAFF_ROLES.includes(r));
}

/** A list endpoint: paged ({ items, total }) or a plain array. */
export function useList<T>(key: unknown[], url: string | null) {
  return useQuery({
    queryKey: ["admin", ...key, url],
    queryFn: async () => {
      const data = await api<T[] | { items: T[]; total: number }>(url!);
      return Array.isArray(data) ? { items: data, total: data.length } : data;
    },
    enabled: !!url,
    placeholderData: prev => prev,
  });
}

export function useOne<T>(url: string | null) {
  return useQuery({ queryKey: ["admin", "one", url], queryFn: () => api<T>(url!), enabled: !!url });
}

/**
 * Runs a write and refreshes everything cached (lists, the record, and the order form's tariffs / payment types /
 * categories). Errors become a toast and are rethrown so the caller can stay in the form.
 */
export function useWrite() {
  const qc = useQueryClient();
  const toast = useToast();
  const m = useMutation({
    mutationFn: ({ url, method, body }: { url: string; method: string; body?: unknown }) => api<unknown>(url, { method, body }),
    onSuccess: () => qc.invalidateQueries(),
    onError: (e: Error) => toast(e.message, "error"),
  });
  return {
    busy: m.isPending,
    run: <T = unknown>(url: string, method: string, body?: unknown, done?: string) =>
      m.mutateAsync({ url, method, body }).then(r => { if (done) toast(done, "success"); return r as T; }),
  };
}

/** Form state: values plus a setter per field. */
export function useForm<T extends object>(initial: T) {
  const [values, setValues] = useState(initial);
  const set = <K extends keyof T>(k: K) => (v: T[K]) => setValues(s => ({ ...s, [k]: v }));
  return { values, set, setValues };
}

/** Empty text → null (the API wants null for "not set"). */
export const orNull = (s: string | null | undefined) => (s == null || s.trim() === "" ? null : s.trim());

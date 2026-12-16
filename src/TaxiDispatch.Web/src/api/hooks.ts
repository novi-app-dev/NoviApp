// Data hooks. Board and cars are refreshed by live push (live.ts); polling stays as a fallback: 5 s while the push
// connection is down, 30 s while it is up.
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, ApiError, q } from "./client";
import type { RideStatusRow, MailLanguage,
  AssignResult, Category, Driver, Estimate, ExpiringDocument, ExpiringDocuments, GeoRoute, NearestUnit, Paged, PartnerCompany, PaymentType, Ride,
  RideRequest, Tariff,
  UnitsResponse, AreaHit, StandQueue, StandArea, CarSuggestion,
  Broadcast, BroadcastAudience, BroadcastRecipients, CannedMessage, Conversation, DriverMessage, MessageThread, UnreadMessages,
} from "./types";
import { useToast } from "../components/Toast";
import { useLiveConnected } from "./live";
import { isUpcomingPrebooking } from "../format";

import { t } from "../i18n";
export const POLL_MS = 5000;
export const LIVE_POLL_MS = 30000;

const usePollMs = () => (useLiveConnected() ? LIVE_POLL_MS : POLL_MS);

export const keys = {
  openRides: ["rides", "open"] as const,
  units: ["units"] as const,
  nearest: (rideId: number) => ["nearest", rideId] as const,
};

export const useOpenRides = () => {
  const refetchInterval = usePollMs();
  return useQuery({ queryKey: keys.openRides, queryFn: () => api<Ride[]>("/api/rides/open"), refetchInterval });
};

export const useUnits = () => {
  const refetchInterval = usePollMs();
  return useQuery({ queryKey: keys.units, queryFn: () => api<UnitsResponse>("/api/units"), refetchInterval });
};

/** Stand queues; under ["units"] so the live unitsChanged push refreshes them together with the cars. */
export const useStandQueues = () => {
  const refetchInterval = usePollMs();
  return useQuery({ queryKey: ["units", "stand-queues"], queryFn: () => api<StandQueue[]>("/api/stands/queues"), refetchInterval });
};

/** Free cars per zone in arrival order (call center zones strip); refreshed with the cars like the stand queues. */
export const useZoneQueues = (enabled = true) => {
  const refetchInterval = usePollMs();
  return useQuery({ queryKey: ["units", "zone-queues"], queryFn: () => api<StandQueue[]>("/api/zones/queues"), refetchInterval, enabled });
};

/** Call center switches (admin System settings): stands / zones strips under the header. */
export const useCallCenterSetting = () =>
  useQuery({
    queryKey: ["settings", "call-center"],
    queryFn: () => api<{ showStands: boolean; showZones: boolean }>("/api/settings/call-center"),
    staleTime: 60_000,
  });

/** "Send ahead" minutes for pre-booked rides (choices + preselected), from the System settings. */
export const usePrebookSetting = () =>
  useQuery({
    queryKey: ["settings", "prebook"],
    queryFn: () => api<{ options: number[]; defaultMinutes: number }>("/api/settings/prebook"),
    staleTime: 5 * 60_000,
  });

/** Ride email on/off + the language preselected on orders (System settings; default sl). */
export const useRideEmailSetting = () =>
  useQuery({
    queryKey: ["settings", "ride-email"],
    queryFn: () => api<{ enabled: boolean; language: MailLanguage }>("/api/settings/ride-email"),
    staleTime: 5 * 60_000,
  });

/** Order form Tab / Enter order from the System settings (null = built-in order). */
export const useOrderFormSetting = () =>
  useQuery({
    queryKey: ["settings", "order-form"],
    queryFn: () => api<{ tabOrder: string[] | null }>("/api/settings/order-form"),
    staleTime: 5 * 60_000,
  });

/** Zones for the order form's drop-down, in list order (they change rarely). */
export const useZoneList = () =>
  useQuery({
    queryKey: ["zone-list"],
    queryFn: async () => (await api<{ id: number; title: string }[]>("/api/zones")).map(z => ({ id: z.id, title: z.title })),
    staleTime: 5 * 60_000,
  });

/** Stand outlines for the map (they change rarely). */
export const useStandAreas = () =>
  useQuery({ queryKey: ["stand-areas"], queryFn: () => api<StandArea[]>("/api/stands"), staleTime: 5 * 60_000 });

/** Zone + stand of a point (the order form's pickup). Rounded so tiny moves reuse the cache. */
export const useLocate = (point: [number, number] | null) => {
  const key = point ? [Math.round(point[0] * 1e5) / 1e5, Math.round(point[1] * 1e5) / 1e5] : null;
  return useQuery({
    queryKey: ["locate", key],
    queryFn: () => api<AreaHit>(`/api/zones/locate?${q({ lat: key![0], lon: key![1] })}`),
    enabled: !!key,
    staleTime: 60_000,
  });
};

export const useNearest = (ride: Ride | undefined) =>
  useQuery({
    queryKey: keys.nearest(ride?.id ?? 0),
    queryFn: () => api<NearestUnit[]>(`/api/rides/${ride!.id}/nearest-units?limit=6`),
    // not for pre-bookings far ahead: the free cars of now say nothing about tomorrow
    enabled: !!ride && (ride.status === "Ordered" || ride.status === "Assigning" || ride.status === "Assigned") && ride.pickupLat != null
      && !isUpcomingPrebooking(ride, Date.now()),
    refetchInterval: 10000,
  });

/** Map tiles (Map:TileUrl) + where an empty map opens (Map:Center); OpenStreetMap / no center when the API can't be asked. */
export const useMapConfig = () =>
  useQuery({
    queryKey: ["map-config"],
    queryFn: () => api<{ tileUrl: string; attribution: string; center?: number[] }>("/api/units/map-config", { anonymous: true })
      .catch(() => ({ tileUrl: "https://tile.openstreetmap.org/{z}/{x}/{y}.png", attribution: t("© OpenStreetMap contributors"), center: undefined })),
    staleTime: Infinity,
  });

/**
 * Order form: free cars nearest to the pickup that meet all the ticked special requests, fastest first.
 * Refreshed every 10 s while the form is open (cars move).
 */
/**
 * Order form: the car to send for this pickup (stand queue → backup stand → zone → backup zones → nearest).
 * standId / zoneId as in the form's drop-downs: null = let the API find them, 0 = none. Refreshed every 10 s.
 */
export const useSuggestionForPoint = (point: [number, number] | null, standId: number | null, zoneId: number | null,
  categoryIds: number[]) =>
  useQuery({
    queryKey: ["nearest", "suggest", point, standId, zoneId, [...categoryIds].sort()],
    queryFn: () => {
      const params = new URLSearchParams({ lat: String(point![0]), lng: String(point![1]) });
      if (standId != null) params.set("standId", String(standId));
      if (zoneId != null) params.set("zoneId", String(zoneId));
      categoryIds.forEach(id => params.append("categoryIds", String(id)));
      return api<CarSuggestion>(`/api/units/suggest?${params}`);
    },
    enabled: !!point,
    refetchInterval: 10000,
    placeholderData: prev => prev,
  });

/** Ride details: the car to send for a waiting ride (its saved stand, zone and requests). */
export const useRideSuggestion = (ride: Ride | undefined) =>
  useQuery({
    queryKey: ["nearest", "suggestion", ride?.id],
    queryFn: () => api<CarSuggestion>(`/api/rides/${ride!.id}/suggestion`),
    enabled: !!ride && ride.status === "Ordered" && ride.pickupLat != null && !isUpcomingPrebooking(ride, Date.now()),
    refetchInterval: 10000,
  });

export const useNearestToPoint = (point: [number, number] | null, categoryIds: number[], limit = 3) =>
  useQuery({
    queryKey: ["nearest-point", point, [...categoryIds].sort(), limit],
    queryFn: () => {
      const params = new URLSearchParams({ lat: String(point![0]), lng: String(point![1]), limit: String(limit) });
      categoryIds.forEach(id => params.append("categoryIds", String(id)));
      return api<NearestUnit[]>(`/api/units/nearest?${params}`);
    },
    enabled: !!point,
    refetchInterval: 10000,
    placeholderData: prev => prev,
  });

/** Road route between two points (through the stops on the way), with the line for the map. Null when routing is down. */
export const useRoute = (from: [number, number] | null, to: [number, number] | null, via: [number, number][] = []) =>
  useQuery({
    queryKey: ["route", from, to, via],
    queryFn: () => api<GeoRoute>(`/api/geo/route?${q({
      fromLat: from![0], fromLng: from![1], toLat: to![0], toLng: to![1], shape: true,
      via: via.length ? via.map(p => p.join(",")).join(";") : undefined,
    })}`).catch(() => null),
    enabled: !!from && !!to,
    staleTime: Infinity,
  });

export const useEstimate = (body: {
  pickupLat: number; pickupLng: number; destinationLat: number; destinationLng: number;
  tariffId: number | null; companyId: number | null; clientId: number | null;
  stops?: { lat: number; lng: number }[];
} | null) =>
  useQuery({
    queryKey: ["estimate", body],
    queryFn: () => api<Estimate>("/api/rides/estimate", { method: "POST", body }),
    enabled: !!body,
    staleTime: 60000,
  });

export const useTariffs = () =>
  useQuery({ queryKey: ["tariffs"], queryFn: () => api<Tariff[]>("/api/tariffs"), staleTime: 300000 });

export const usePaymentTypes = () =>
  useQuery({ queryKey: ["payment-types"], queryFn: () => api<PaymentType[]>("/api/paymenttypes?callCenter=true"), staleTime: 300000 });

/** External (partner) companies for the order form's company drop-down, by name. */
/** Every company (the list endpoint caps a page at 500; the customer has ~700). */
export async function allCompanies<T>(): Promise<T[]> {
  const items: T[] = [];
  for (let page = 1; ; page++) {
    const res = await api<Paged<T>>(`/api/companies?${q({ page, pageSize: 500 })}`);
    items.push(...res.items);
    if (!res.items.length || items.length >= res.total) return items;
  }
}

export const usePartnerCompanies = () =>
  useQuery({
    queryKey: ["partner-companies"],
    queryFn: async () => (await allCompanies<PartnerCompany>())
      .filter(c => c.companyType === "External"),
    staleTime: 60000,
  });

/** Ride status names + colours (ride_statuses); changed rarely, by an admin. */
export const useRideStatuses = () =>
  useQuery({ queryKey: ["ride-statuses"], queryFn: () => api<RideStatusRow[]>("/api/ride-statuses"), staleTime: 300000 });

export const useCategories = () =>
  useQuery({ queryKey: ["categories"], queryFn: () => api<Category[]>("/api/categories"), staleTime: 300000 });

export const useDriverSearch = (search: string) =>
  useQuery({
    queryKey: ["drivers", search],
    queryFn: () => api<Paged<Driver>>(`/api/drivers?${q({ search, pageSize: 8 })}`),
    enabled: search.trim().length >= 2,
    staleTime: 30000,
  });

/**
 * Runs a ride action, then refreshes the board, the cars and the nearest list.
 * Errors become a toast; 409 (the ride changed meanwhile) also reloads the board.
 */
export function useRideAction() {
  const qc = useQueryClient();
  const toast = useToast();
  return useMutation({
    mutationFn: ({ path, method = "POST", body }: { path: string; method?: string; body?: unknown }) =>
      api<unknown>(path, { method, body }),
    onSuccess: () => refreshAll(qc),
    onError: (e: Error) => {
      toast(e.message, "error");
      if (e instanceof ApiError && e.status === 409) refreshAll(qc);
    },
  });
}

export function refreshAll(qc: ReturnType<typeof useQueryClient>) {
  qc.invalidateQueries({ queryKey: keys.openRides });
  qc.invalidateQueries({ queryKey: keys.units });
  qc.invalidateQueries({ queryKey: ["nearest"] });
}

export const rideApi = {
  create: (body: RideRequest) => api<Ride>("/api/rides", { method: "POST", body }),
  update: (id: number, body: RideRequest) => api<void>(`/api/rides/${id}`, { method: "PUT", body }),
  assign: (id: number, driverId: number | null, vehicleId?: number | null) =>
    api<AssignResult>(`/api/rides/${id}/assign`, { method: "POST", body: { driverId, vehicleId: vehicleId ?? null } }),
};

/** Days ahead to warn about documents (Admin → Settings, default 30). */
export const useWarnDays = () =>
  useQuery({
    queryKey: ["settings", "documents"],
    queryFn: () => api<{ warnDays: number }>("/api/settings/documents"),
    staleTime: 300000,
  }).data?.warnDays ?? 30;

/** Expired / soon expiring driver and vehicle documents (call center warning). */
/** Hides document warnings for the logged-in user; they come back after 5 days (API: DocumentExpiry.SnoozeDays). */
export const useSnoozeDocuments = () => {
  const qc = useQueryClient();
  const toast = useToast();
  return useMutation({
    mutationFn: (items: ExpiringDocument[]) => api<{ until: string }>("/api/documents/snooze", {
      method: "POST",
      body: { items: items.map(d => ({ ownerKind: d.ownerKind, ownerId: d.ownerId, documentType: d.documentType, documentNumber: d.documentNumber })) },
    }),
    onSuccess: (_r, items) => {
      const key = (d: ExpiringDocument) => `${d.ownerKind}-${d.ownerId}-${d.documentType}`;
      const gone = new Set(items.map(key));
      qc.setQueryData<ExpiringDocuments>(["documents", "expiring"], old => old && { ...old, items: old.items.filter(d => !gone.has(key(d))) });
      qc.invalidateQueries({ queryKey: ["documents"] });
    },
    onError: (e: Error) => toast(e.message, "error"),
  });
};

export const useExpiringDocuments = () =>
  useQuery({
    queryKey: ["documents", "expiring"],
    queryFn: () => api<ExpiringDocuments>("/api/documents/expiring"),
    refetchInterval: 600000,
    refetchOnWindowFocus: true,
    staleTime: 60000,
  });

// --- Driver messages: refreshed by the "messagesChanged" push (live.ts invalidates ["messages"]) ---
export const useUnreadMessages = () => {
  const refetchInterval = usePollMs();
  return useQuery({ queryKey: ["messages", "unread"], queryFn: () => api<UnreadMessages>("/api/messages/unread"), refetchInterval });
};

export const useConversations = (enabled: boolean) =>
  useQuery({ queryKey: ["messages", "conversations"], queryFn: () => api<Conversation[]>("/api/messages/conversations"), enabled });

export const useMessageThread = (driverId: number | null) =>
  useQuery({
    queryKey: ["messages", "thread", driverId],
    queryFn: () => api<MessageThread>(`/api/messages/driver/${driverId}?limit=100`),
    enabled: driverId != null,
  });

export const useCannedMessages = () =>
  useQuery({ queryKey: ["canned-messages"], queryFn: () => api<CannedMessage[]>("/api/messages/canned/dispatcher"), staleTime: 300000 });

export function useSendMessage() {
  const qc = useQueryClient();
  const toast = useToast();
  return useMutation({
    mutationFn: ({ driverId, text, rideId }: { driverId: number; text: string; rideId?: number | null }) =>
      api<DriverMessage>(`/api/messages/driver/${driverId}`, { method: "POST", body: { text, rideId: rideId ?? null } }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["messages"] }),
    onError: e => toast(e instanceof ApiError ? e.message : t("Message not sent"), "error"),
  });
}

export function useMarkMessagesRead() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (driverId: number) => api<void>(`/api/messages/driver/${driverId}/read`, { method: "POST" }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["messages"] }),
  });
}

export const useBroadcasts = () =>
  useQuery({ queryKey: ["messages", "broadcasts"], queryFn: () => api<Broadcast[]>("/api/messages/broadcasts") });

/** Who a message to many drivers would reach now; working drivers change with the car feed. */
export const useBroadcastRecipients = () =>
  useQuery({ queryKey: ["units", "broadcast-recipients"], queryFn: () => api<BroadcastRecipients>("/api/messages/broadcasts/recipients"), refetchInterval: 30000 });

export function useSendBroadcast() {
  const qc = useQueryClient();
  const toast = useToast();
  return useMutation({
    mutationFn: (body: { text: string; audience: BroadcastAudience }) => api<Broadcast>("/api/messages/broadcasts", { method: "POST", body }),
    onSuccess: b => {
      qc.invalidateQueries({ queryKey: ["messages"] });
      toast(t("Message sent to {n} drivers", { n: b.recipients }), "success");
    },
    onError: e => toast(e instanceof ApiError ? e.message : t("Message not sent"), "error"),
  });
}

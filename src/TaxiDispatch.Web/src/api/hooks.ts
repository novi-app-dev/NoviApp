// Data hooks. Board and cars are refreshed by live push (live.ts); polling stays as a fallback: 5 s while the push
// connection is down, 30 s while it is up.
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, ApiError, q } from "./client";
import type {
  AssignResult, Category, Driver, Estimate, ExpiringDocuments, GeoRoute, NearestUnit, Paged, PartnerCompany, PaymentType, Ride,
  RideRequest, Tariff,
  UnitsResponse,
} from "./types";
import { useToast } from "../components/Toast";
import { useLiveConnected } from "./live";
import { isUpcomingPrebooking } from "../format";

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

export const useNearest = (ride: Ride | undefined) =>
  useQuery({
    queryKey: keys.nearest(ride?.id ?? 0),
    queryFn: () => api<NearestUnit[]>(`/api/rides/${ride!.id}/nearest-units?limit=6`),
    // not for pre-bookings far ahead: the free cars of now say nothing about tomorrow
    enabled: !!ride && (ride.status === "Ordered" || ride.status === "Assigned") && ride.pickupLat != null
      && !isUpcomingPrebooking(ride, Date.now()),
    refetchInterval: 10000,
  });

/** Map tiles (Map:TileUrl); OpenStreetMap when the API can't be asked. */
export const useMapConfig = () =>
  useQuery({
    queryKey: ["map-config"],
    queryFn: () => api<{ tileUrl: string; attribution: string }>("/api/units/map-config", { anonymous: true })
      .catch(() => ({ tileUrl: "https://tile.openstreetmap.org/{z}/{x}/{y}.png", attribution: "© OpenStreetMap contributors" })),
    staleTime: Infinity,
  });

/**
 * Order form: free cars nearest to the pickup that meet all the ticked special requests, fastest first.
 * Refreshed every 10 s while the form is open (cars move).
 */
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

/** Road route between two points, with the line for the map. Null when routing is down. */
export const useRoute = (from: [number, number] | null, to: [number, number] | null) =>
  useQuery({
    queryKey: ["route", from, to],
    queryFn: () => api<GeoRoute>(`/api/geo/route?${q({ fromLat: from![0], fromLng: from![1], toLat: to![0], toLng: to![1], shape: true })}`)
      .catch(() => null),
    enabled: !!from && !!to,
    staleTime: Infinity,
  });

export const useEstimate = (body: {
  pickupLat: number; pickupLng: number; destinationLat: number; destinationLng: number;
  tariffId: number | null; companyId: number | null; clientId: number | null;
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
export const usePartnerCompanies = () =>
  useQuery({
    queryKey: ["partner-companies"],
    queryFn: async () => (await api<Paged<PartnerCompany>>("/api/companies?pageSize=500")).items
      .filter(c => c.companyType === "External"),
    staleTime: 60000,
  });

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
export const useExpiringDocuments = () =>
  useQuery({
    queryKey: ["documents", "expiring"],
    queryFn: () => api<ExpiringDocuments>("/api/documents/expiring"),
    refetchInterval: 600000,
    refetchOnWindowFocus: true,
    staleTime: 60000,
  });

// Data hooks. Board and cars poll every 5 s until the API pushes changes (SignalR, later).
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, ApiError, q } from "./client";
import type {
  AssignResult, Category, Driver, Estimate, GeoRoute, NearestUnit, Paged, PaymentType, Ride, RideRequest, Tariff, UnitsResponse,
} from "./types";
import { useToast } from "../components/Toast";
import { isUpcomingPrebooking } from "../format";

export const POLL_MS = 5000;

export const keys = {
  openRides: ["rides", "open"] as const,
  units: ["units"] as const,
  nearest: (rideId: number) => ["nearest", rideId] as const,
};

export const useOpenRides = () =>
  useQuery({ queryKey: keys.openRides, queryFn: () => api<Ride[]>("/api/rides/open"), refetchInterval: POLL_MS });

export const useUnits = () =>
  useQuery({ queryKey: keys.units, queryFn: () => api<UnitsResponse>("/api/units"), refetchInterval: POLL_MS });

export const useNearest = (ride: Ride | undefined) =>
  useQuery({
    queryKey: keys.nearest(ride?.id ?? 0),
    queryFn: () => api<NearestUnit[]>(`/api/rides/${ride!.id}/nearest-units?limit=6`),
    // not for pre-bookings far ahead: the free cars of now say nothing about tomorrow
    enabled: !!ride && (ride.status === "Ordered" || ride.status === "Assigned") && ride.pickupLat != null
      && !isUpcomingPrebooking(ride, Date.now()),
    refetchInterval: 10000,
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

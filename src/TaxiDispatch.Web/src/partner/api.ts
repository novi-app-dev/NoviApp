// Partner portal data (/api/partner/*): the API filters everything by the user's company.
import { useQuery } from "@tanstack/react-query";
import { api, q } from "../api/client";
import type { Category, MailLanguage, RideSource, RideStatus, Unit } from "../api/types";

export interface PartnerMe {
  role: string; companyId: number; company: string; companyType: "Internal" | "External";
  canSeeRides: boolean; canOrder: boolean; companyAddress: string | null; categoryIds: number[];
  /** The company gets the ride-end email: orders choose its language. */
  companyHasEmail: boolean;
  /** Preselected ride email language (System settings, default sl). */
  mailLanguage: MailLanguage;
}

export interface PartnerStop { address: string; lat: number | null; lng: number | null }

export interface PartnerRide {
  id: number; status: RideStatus; source: RideSource; archived: boolean; createdAt: string; orderedBy: string | null;
  pickupAt: string | null; prebookAlertMinutes: number | null;
  pickupAddress: string; pickupLat: number | null; pickupLng: number | null;
  destinationAddress: string | null; destinationLat: number | null; destinationLng: number | null; stops: PartnerStop[];
  passengerName: string | null; passengerPhone: string | null; passengers: number; note: string | null;
  /** Language of the ride-end email (null = Slovenian). */
  mailLanguage?: MailLanguage | null;
  driver: string | null; driverNumber: string | null; vehicle: string | null;
  assignedAt: string | null; pickedUpAt: string | null; completedAt: string | null; cancelledAt: string | null; cancelReason: string | null;
  routeDistanceKm: number | null; estimatedPriceMin: number | null; estimatedPriceMax: number | null; finalPrice: number | null;
  categoryIds: number[]; specialRequests: string[];
  /** Payment breakdown of a completed ride; commission only for driver firms. */
  fullPrice?: number | null; discountAmount?: number | null; vatPercent?: number | null; vatAmount?: number | null;
  netPrice?: number | null; commissionPercent?: number | null; commissionAmount?: number | null; driverMonthlyPayment?: boolean | null;
}

/** Query string of the rides list filters (shared by the list, the totals and the exports). */
export const rideFilterQuery = (f: Omit<RideFilter, "page">) => q({
  from: f.from ? new Date(f.from + "T00:00").toISOString() : null,
  to: f.to ? new Date(new Date(f.to + "T00:00").getTime() + 86400000).toISOString() : null,
  status: f.status || null, search: f.search.trim() || null,
});

export interface PartnerDriver {
  id: number; name: string; surname: string; driverNumber: string | null; phone: string; email: string | null;
  blocked: boolean; active: boolean; defaultVehicleId: number | null; defaultVehicle: string | null; defaultVehicleNumber: string | null;
}

export interface PartnerVehicle {
  id: number; registration: string; vehicleNumber: string | null; make: string; model: string; color: string | null;
  year: number | null; seats: number; blocked: boolean; active: boolean;
}

interface Paged<T> { items: T[]; total: number; page: number; pageSize: number }

/** Partners have no live push: the open list refreshes every 15 s. */
const POLL_MS = 15000;

export const usePartnerMe = () =>
  useQuery({ queryKey: ["partner", "me"], queryFn: () => api<PartnerMe>("/api/partner/me"), staleTime: 60000 });

export const useOpenPartnerRides = (enabled: boolean) =>
  useQuery({
    queryKey: ["partner", "rides", "open"], enabled, refetchInterval: POLL_MS,
    queryFn: () => api<Paged<PartnerRide>>("/api/partner/rides?open=true"),
  });

export interface RideFilter { from: string; to: string; status: string; search: string; page: number }

/** from / to are local dates (yyyy-mm-dd); to is inclusive. */
export const usePartnerRides = (f: RideFilter, enabled: boolean) =>
  useQuery({
    queryKey: ["partner", "rides", f], enabled,
    queryFn: () => api<Paged<PartnerRide>>(`/api/partner/rides?${rideFilterQuery(f)}&${q({ page: f.page, pageSize: 50 })}`),
  });

export const usePartnerUnits = (enabled: boolean) =>
  useQuery({
    queryKey: ["partner", "units"], enabled, refetchInterval: 5000,
    queryFn: () => api<{ feedOk: boolean; units: Unit[] }>("/api/partner/units"),
  });

export const usePartnerDrivers = (enabled: boolean) =>
  useQuery({ queryKey: ["partner", "drivers"], enabled, queryFn: () => api<PartnerDriver[]>("/api/partner/drivers") });

export const usePartnerVehicles = (enabled: boolean) =>
  useQuery({ queryKey: ["partner", "vehicles"], enabled, queryFn: () => api<PartnerVehicle[]>("/api/partner/vehicles") });

export const usePartnerCategories = (enabled: boolean) =>
  useQuery({ queryKey: ["partner", "categories"], enabled, staleTime: 300000, queryFn: () => api<Category[]>("/api/partner/categories") });

/** Ride can still be changed online (no car sent yet). */
export const canEditRide = (r: PartnerRide) => !r.archived && r.status === "Ordered";
/** Ride can be cancelled online (not once the passenger is in the car). */
export const canCancelRide = (r: PartnerRide) => !r.archived && (r.status === "Ordered" || r.status === "Assigning" || r.status === "Assigned");

/** A map point when both coordinates are known. */
export const point = (lat: number | null, lng: number | null): [number, number] | null =>
  (lat != null && lng != null ? [lat, lng] : null);

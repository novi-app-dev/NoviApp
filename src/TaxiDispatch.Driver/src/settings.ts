import { useQuery } from "@tanstack/react-query";
import { api } from "./api";

/** Driver app settings from the admin "Driver app" page; re-read every minute. Both lists count as on until loaded. */
export interface AppSettings { showStands: boolean; showZones: boolean; zoneFreeCars: boolean; zoneBusyCars: boolean; heatMap: boolean }

const DEFAULTS: AppSettings = { showStands: true, showZones: true, zoneFreeCars: true, zoneBusyCars: false, heatMap: false };

export function useAppSettings(): AppSettings {
  const q = useQuery({
    queryKey: ["appSettings"], queryFn: () => api<AppSettings>("/api/driver/settings"),
    refetchInterval: 60000, staleTime: 30000,
  });
  return q.data ?? DEFAULTS;
}

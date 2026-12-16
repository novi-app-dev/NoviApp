import { useQuery } from "@tanstack/react-query";
import { useEffect } from "react";
import { api } from "./api";
import { rememberInstallationTheme } from "./theme";

/** Driver app settings from the admin "Driver app" page; re-read every minute. Both lists count as on until loaded. */
/** theme = the installation's default colour theme (admin Appearance). */
export interface AppSettings { showStands: boolean; showZones: boolean; zoneFreeCars: boolean; zoneBusyCars: boolean; heatMap: boolean; theme?: string }

const DEFAULTS: AppSettings = { showStands: true, showZones: true, zoneFreeCars: true, zoneBusyCars: false, heatMap: false };

export function useAppSettings(): AppSettings {
  const q = useQuery({
    queryKey: ["appSettings"], queryFn: () => api<AppSettings>("/api/driver/settings"),
    refetchInterval: 60000, staleTime: 30000,
  });
  useEffect(() => { if (q.data?.theme) void rememberInstallationTheme(q.data.theme); }, [q.data?.theme]);
  return q.data ?? DEFAULTS;
}

import { useEffect, useRef } from "react";
import { useMap } from "react-leaflet";
import { useMapConfig } from "../api/hooks";

export type LatLng = [number, number];

/** Used until /api/units/map-config answers (and when it can't): Ljubljana. */
export const DEFAULT_CENTER: LatLng = [46.0569, 14.5058];

/** Where an empty map opens: the installation's Map:Center (cached after the first map), else the default. */
export function useStartCenter(): LatLng {
  const c = useMapConfig().data?.center;
  return c && c.length === 2 ? [c[0], c[1]] : DEFAULT_CENTER;
}

/**
 * Put inside a MapContainer that opened on useStartCenter(): when the configured center arrives later (first map of
 * the page), the map moves there, unless something already moved it (a fit to its cars / areas, the user).
 */
export function MapStart() {
  const map = useMap();
  const config = useMapConfig().data;
  const moved = useRef(false);
  useEffect(() => {
    const mark = () => { moved.current = true; };
    map.on("movestart", mark);
    return () => { map.off("movestart", mark); };
  }, [map]);
  useEffect(() => {
    const c = config?.center;
    if (!c || c.length !== 2 || moved.current) return;
    const now = map.getCenter();
    if (Math.abs(now.lat - c[0]) > 1e-6 || Math.abs(now.lng - c[1]) > 1e-6) map.setView([c[0], c[1]], map.getZoom(), { animate: false });
  }, [map, config]);
  return null;
}

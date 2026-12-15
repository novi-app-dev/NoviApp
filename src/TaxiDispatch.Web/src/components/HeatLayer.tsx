import { useMemo } from "react";
import { Pane, Polygon } from "react-leaflet";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import { HEAT_COLOURS, hexCorners, type HeatMap } from "../heat";

/** Busy areas on the dispatcher map: the drivers' heat map hexagons under the cars and rides, refreshed every 2 min. */
export function useHeatMap(enabled: boolean) {
  return useQuery({
    queryKey: ["heatmap"], queryFn: () => api<HeatMap>("/api/units/heatmap"),
    enabled, refetchInterval: 120_000, staleTime: 60_000,
  });
}

export function HeatLayer({ data }: { data: HeatMap }) {
  const shapes = useMemo(() => data.cells.map(c => ({
    key: `${c.lat},${c.lng}`, corners: hexCorners(c.lat, c.lng, data.cellMeters, data.refLat), level: c.level,
  })), [data]);
  return (
    <Pane name="heat" style={{ zIndex: 350, pointerEvents: "none" }}>
      {shapes.map(s => (
        <Polygon key={s.key} positions={s.corners} interactive={false}
          pathOptions={{ stroke: false, fillColor: HEAT_COLOURS[s.level - 1] ?? HEAT_COLOURS[0], fillOpacity: 0.38 }} />
      ))}
    </Pane>
  );
}

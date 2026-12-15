/** Heat map of busy areas (GET /api/units/heatmap): hexagon centres with level 1 warm, 2 hot, 3 very hot. */
export interface HeatMap { cellMeters: number; refLat: number; cells: { lat: number; lng: number; level: number }[]; at: string }

export const HEAT_COLOURS = ["#fde68a", "#fb923c", "#dc2626"];

/**
 * Corners of a hexagon from its centre (pointy-top, the same flat projection as the API's HexGrid and the driver app:
 * x = lng · cos(refLat) · 111 320 m, y = lat · 110 574 m); cellMeters = width across the flat sides.
 */
export function hexCorners(lat: number, lng: number, cellMeters: number, refLat: number): [number, number][] {
  const perLat = 110574, perLng = 111320 * Math.cos(refLat * Math.PI / 180), size = cellMeters / Math.sqrt(3);
  const cx = lng * perLng, cy = lat * perLat;
  return [0, 1, 2, 3, 4, 5].map(i => {
    const a = (60 * i - 30) * Math.PI / 180;
    return [(cy + size * Math.sin(a)) / perLat, (cx + size * Math.cos(a)) / perLng];
  });
}

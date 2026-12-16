import L from "leaflet";
import { useState } from "react";
import { Marker, Polygon, Popup, Tooltip, useMapEvents } from "react-leaflet";
import { useStandAreas, useStandQueues } from "../api/hooks";
import { QueueList, shortStand } from "./StandStrip";
import { labelledStands } from "../standLabels";

/** "NAME · n" label in the middle of a stand; not interactive, so hovering it still counts as hovering the stand. */
function labelIcon(text: string, busy: boolean) {
  return L.divIcon({
    className: "", iconSize: [0, 0],
    html: `<span class="stand-label${busy ? "" : " idle"}">${text.replace(/[&<>"]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c]!))}</span>`,
  });
}

/** Average of the corners (like Polygons.Center in the API). */
const center = (poly: [number, number][]): [number, number] =>
  [poly.reduce((s, p) => s + p[0], 0) / poly.length, poly.reduce((s, p) => s + p[1], 0) / poly.length];

/** Current map bounds, updated after every pan / zoom. */
function useBounds() {
  const map = useMapEvents({ moveend: () => setBounds(map.getBounds()), zoomend: () => setBounds(map.getBounds()) });
  const [bounds, setBounds] = useState(() => map.getBounds());
  return bounds;
}

/**
 * Map window: taxi stand outlines (location polygons) labelled with the number of cars waiting. Hovering a stand shows
 * its queue (the same list as the click popup, user's request); a click pins it as a popup.
 * Not interactive while an address is being picked, so the click sets the address instead.
 */
export function StandLayer({ picking }: { picking: boolean }) {
  const areas = useStandAreas();
  const queues = useStandQueues();
  const bounds = useBounds();
  const cars = (id: number) => queues.data?.find(s => s.standId === id)?.cars.length ?? 0;
  const inView = (areas.data ?? []).filter(a => a.locationPolygon.length >= 3)
    .map(a => ({ a, at: center(a.locationPolygon) }))
    .filter(x => bounds.contains(x.at));
  return <>
    {(areas.data ?? []).filter(a => a.locationPolygon.length >= 3).map(a => {
      const q = queues.data?.find(s => s.standId === a.id);
      const n = q?.cars.length ?? 0;
      return (
        <Polygon key={`stand-${a.id}-${picking}`} positions={a.locationPolygon} interactive={!picking}
          pathOptions={{ color: "#7c3aed", weight: 2, opacity: .8, fillOpacity: n ? .18 : .06 }}>
          {q && !picking && <Tooltip sticky direction="top" offset={[0, -10]} className="stand-hover"><QueueList queue={q} /></Tooltip>}
          {q && <Popup><QueueList queue={q} /></Popup>}
        </Polygon>
      );
    })}
    {labelledStands(inView, x => cars(x.a.id) > 0).map(({ a, at }) => {
      const n = cars(a.id);
      return <Marker key={`stand-label-${a.id}-${n}`} position={at} interactive={false}
        icon={labelIcon(`${shortStand(a.title)} · ${n}`, n > 0)} />;
    })}
  </>;
}

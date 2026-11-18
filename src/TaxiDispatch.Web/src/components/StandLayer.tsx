import { Polygon, Popup, Tooltip } from "react-leaflet";
import { useStandAreas, useStandQueues } from "../api/hooks";
import { QueueList, shortStand } from "./StandStrip";

/**
 * Map window: taxi stand outlines (location polygons) labelled with the number of cars waiting; click one for its queue.
 * Not clickable while an address is being picked, so the click sets the address instead.
 */
export function StandLayer({ picking }: { picking: boolean }) {
  const areas = useStandAreas();
  const queues = useStandQueues();
  return <>
    {(areas.data ?? []).map(a => {
      const q = queues.data?.find(s => s.standId === a.id);
      const n = q?.cars.length ?? 0;
      return (
        <Polygon key={`stand-${a.id}-${picking}`} positions={a.locationPolygon} interactive={!picking}
          pathOptions={{ color: "#7c3aed", weight: 2, opacity: .8, fillOpacity: n ? .18 : .06 }}>
          <Tooltip permanent direction="center" className={`stand-label${n ? "" : " idle"}`}>{shortStand(a.title)} · {n}</Tooltip>
          {q && <Popup><QueueList queue={q} /></Popup>}
        </Polygon>
      );
    })}
  </>;
}

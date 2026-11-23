import { useEffect } from "react";
import L from "leaflet";
import { MapContainer, Marker, Polyline, TileLayer, useMap } from "react-leaflet";
import { useMapConfig, useRoute } from "../api/hooks";
import { stopIcon, type LatLng } from "./DispatchMap";
import { t } from "../i18n";

const flags = new Map<string, L.DivIcon>();
function flag(letter: "A" | "B") {
  let icon = flags.get(letter);
  if (!icon) {
    icon = L.divIcon({ className: "", iconSize: [26, 26], iconAnchor: [13, 13], html: `<div class="flag ${letter}">${letter}</div>` });
    flags.set(letter, icon);
  }
  return icon;
}

interface Props {
  pickup: LatLng | null;
  destination: LatLng | null;
  /** Located extra stops, in order. */
  stops: LatLng[];
}

/** Read-only map of one ride: A, numbered stops, B and the road route (dashed straight lines when routing is down). */
export function RideMap({ pickup, destination, stops }: Props) {
  const tiles = useMapConfig();
  const route = useRoute(pickup, destination, stops);
  if (!pickup && !destination) return <p className="muted small ride-map-empty">{t("No location")}</p>;
  const line = pickup && destination ? route.data?.shape ?? [pickup, ...stops, destination] : null;
  return (
    <MapContainer center={pickup ?? destination!} zoom={13} className="ride-map" attributionControl={false}>
      {tiles.data && <TileLayer url={tiles.data.tileUrl} maxZoom={19} />}
      <Fit points={[pickup, ...stops, destination]} />
      {line && <Polyline positions={line} pathOptions={{ color: "#2563eb", weight: 5, opacity: .8, dashArray: route.data?.shape ? undefined : "6 8" }} />}
      {stops.map((p, i) => <Marker key={i} position={p} icon={stopIcon(i + 1)} />)}
      {pickup && <Marker position={pickup} icon={flag("A")} zIndexOffset={800} />}
      {destination && <Marker position={destination} icon={flag("B")} zIndexOffset={800} />}
    </MapContainer>
  );
}

function Fit({ points }: { points: (LatLng | null)[] }) {
  const map = useMap();
  const pts = points.filter((p): p is LatLng => p != null);
  const key = pts.map(p => p.join(",")).join(";");
  useEffect(() => {
    map.invalidateSize();
    if (pts.length === 1) map.setView(pts[0], 15);
    else if (pts.length > 1) map.fitBounds(L.latLngBounds(pts), { padding: [28, 28], maxZoom: 16 });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, map]);
  return null;
}

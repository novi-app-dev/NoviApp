import { useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import L from "leaflet";
import { MapContainer, Marker, Polygon, Polyline, TileLayer, Tooltip, useMap, useMapEvents } from "react-leaflet";
import { useMapConfig } from "../api/hooks";
import { MapStart, useStartCenter } from "../components/MapStart";

import { t } from "../i18n";
export type Pt = [number, number];

/** One polygon the editor can change (a zone has one, a stand two). */
export interface EditLayer { key: string; label: string; color: string; points: Pt[] }
/** Other areas drawn faded for orientation (other zones, other stands); clicking one calls onContextClick. */
export interface ContextArea { id: number; title: string; points: Pt[] }

interface Props {
  layers: EditLayer[];
  active: string;
  onActive: (key: string) => void;
  onChange: (key: string, points: Pt[]) => void;
  context?: ContextArea[];
  readOnly?: boolean;
  tools?: ReactNode;          // extra buttons in the toolbar (e.g. "copy from stand location")
}

const vertexIcon = (color: string) =>
  L.divIcon({ className: "poly-vertex", html: `<span style="border-color:${color}"></span>`, iconSize: [14, 14] });
const midIcon = (color: string) =>
  L.divIcon({ className: "poly-mid", html: `<span style="border-color:${color}"></span>`, iconSize: [12, 12] });

/**
 * OpenStreetMap polygon editor for the admin page.
 * Empty polygon: click the map to add corners, click the first corner (or Finish) to close it.
 * Finished polygon: drag a corner to move it, click / drag the small mid-point to add a corner, right-click
 * (or double-click) a corner to remove it. "Redraw" starts over, Undo steps back.
 */
export function PolygonEditor({ layers, active, onActive, onChange, context = [], readOnly, tools }: Props) {
  const tiles = useMapConfig();
  const startCenter = useStartCenter();
  const layer = layers.find(l => l.key === active) ?? layers[0];
  // drawing = adding corners by clicking; starts on when the active polygon is empty
  const [drawing, setDrawing] = useState(() => !readOnly && layer.points.length < 3);
  const undo = useRef<{ key: string; points: Pt[] }[]>([]);
  const [, bump] = useState(0);

  useEffect(() => { setDrawing(!readOnly && layer.points.length < 3); }, [active]); // eslint-disable-line react-hooks/exhaustive-deps

  /** Every change goes through here so Undo can step back. */
  function change(points: Pt[], key = layer.key) {
    const before = layers.find(l => l.key === key)!.points;
    undo.current.push({ key, points: before });
    if (undo.current.length > 100) undo.current.shift();
    onChange(key, points);
    bump(n => n + 1);
  }
  function stepBack() {
    const last = undo.current.pop();
    if (!last) return;
    onChange(last.key, last.points);
    if (last.key !== active) onActive(last.key);
    else setDrawing(last.points.length < 3); // undoing "Redraw" gives back a finished polygon
    bump(n => n + 1);
  }

  const pts = layer.points;
  const round = (p: L.LatLng): Pt => [Math.round(p.lat * 1e7) / 1e7, Math.round(p.lng * 1e7) / 1e7];

  return (
    <div className="poly-editor">
      <div className="poly-tools">
        {layers.length > 1 && (
          <div className="seg" role="tablist" aria-label={t("Polygon")}>
            {layers.map(l => (
              <button key={l.key} type="button" role="tab" aria-selected={l.key === layer.key}
                className={l.key === layer.key ? "on" : ""} onClick={() => onActive(l.key)}>
                <i style={{ background: l.color }} /> {l.label} <span className="muted small">({l.points.length})</span>
              </button>
            ))}
          </div>
        )}
        {!readOnly && <>
          {drawing
            ? <button type="button" className="primary" disabled={pts.length < 3} onClick={() => setDrawing(false)}>{t("Finish")}</button>
            : <button type="button" onClick={() => { change([]); setDrawing(true); }}>{t("Redraw")}</button>}
          <button type="button" disabled={undo.current.length === 0} onClick={stepBack}>{t("Undo")}</button>
          {tools}
        </>}
      </div>
      <div className={`poly-map-wrap${drawing ? " drawing" : ""}`}>
        <MapContainer center={startCenter} zoom={12} className="poly-map" doubleClickZoom={false}>
          <MapStart />
          {tiles.data && <TileLayer url={tiles.data.tileUrl} attribution={tiles.data.attribution} maxZoom={19} />}
          <FitOnce layers={layers} context={context} />
          <Clicks active={drawing && !readOnly} onClick={p => change([...pts, round(p)])} />

          {context.map(c => (
            // clicks bubble to the map, so drawing over another area still adds corners
            <Polygon key={`c${c.id}`} positions={c.points}
              pathOptions={{ color: "#475467", weight: 2, opacity: .7, dashArray: "6 5", fillColor: "#667085", fillOpacity: .1 }}>
              <Tooltip sticky>{c.title}</Tooltip>
            </Polygon>
          ))}

          {/* the polygons not being edited, drawn solid but untouchable */}
          {layers.filter(l => l.key !== layer.key && l.points.length >= 3).map(l => (
            <Polygon key={l.key} positions={l.points} pathOptions={{ color: l.color, weight: 2, fillOpacity: .12 }}
              eventHandlers={{ click: () => onActive(l.key) }} />
          ))}

          {drawing
            ? pts.length > 0 && <Polyline positions={pts} pathOptions={{ color: layer.color, weight: 3, dashArray: "6 4" }} />
            : pts.length >= 3 && <Polygon positions={pts} pathOptions={{ color: layer.color, weight: 3, fillOpacity: .22 }} interactive={false} />}

          {!readOnly && pts.map((p, i) => (
            <Marker key={`v${i}`} position={p} icon={vertexIcon(layer.color)} draggable={!drawing}
              zIndexOffset={i === 0 ? 1000 : 500}
              eventHandlers={{
                click: () => { if (drawing && i === 0 && pts.length >= 3) setDrawing(false); },
                dragend: e => change(pts.map((q, j) => (j === i ? round((e.target as L.Marker).getLatLng()) : q))),
                contextmenu: () => { if (pts.length > 3) change(pts.filter((_, j) => j !== i)); },
                dblclick: () => { if (!drawing && pts.length > 3) change(pts.filter((_, j) => j !== i)); },
              }}>
              {drawing && i === 0 && pts.length >= 3 && <Tooltip direction="top" offset={[0, -8]}>{t("Click to close")}</Tooltip>}
            </Marker>
          ))}

          {!readOnly && !drawing && pts.length >= 3 && pts.map((p, i) => {
            const q = pts[(i + 1) % pts.length];
            const mid: Pt = [(p[0] + q[0]) / 2, (p[1] + q[1]) / 2];
            const insert = (at: Pt) => change([...pts.slice(0, i + 1), at, ...pts.slice(i + 1)]);
            return (
              <Marker key={`m${i}-${pts.length}`} position={mid} icon={midIcon(layer.color)} draggable opacity={.8}
                eventHandlers={{
                  click: () => insert(mid),
                  dragend: e => insert(round((e.target as L.Marker).getLatLng())),
                }} />
            );
          })}
        </MapContainer>
      </div>
        {!readOnly && <p className="muted small poly-hint">
          {drawing
            ? pts.length < 3 ? t("Click the map to add corners of “{area}” ({n} so far).", { area: layer.label, n: pts.length })
              : t("Keep clicking to add corners; click the first corner or Finish to close.")
            : t("Drag a corner to move it · click a mid-point to add one · right-click a corner to remove it.")}
        </p>}
    </div>
  );
}

function Clicks({ active, onClick }: { active: boolean; onClick: (p: L.LatLng) => void }) {
  useMapEvents({ click: e => { if (active) onClick(e.latlng); } });
  return null;
}

/** Fits the map to the record's polygons once (or to the other areas when the record has none yet). */
function FitOnce({ layers, context }: { layers: EditLayer[]; context: ContextArea[] }) {
  const map = useMap();
  const done = useRef(false);
  const own = layers.flatMap(l => l.points);
  const other = context.flatMap(c => c.points);
  useEffect(() => {
    if (done.current) return;
    const pts = own.length ? own : other;
    if (!pts.length) return;
    // a little later: the container may not have its final size yet on the first render
    const tItem = setTimeout(() => {
      done.current = true;
      map.invalidateSize();
      map.fitBounds(L.latLngBounds(pts), { padding: [24, 24], maxZoom: 17 });
    }, 50);
    return () => clearTimeout(tItem);
  }, [own.length, other.length]); // eslint-disable-line react-hooks/exhaustive-deps
  return null;
}

/** Read-only map of all areas (shown when nothing is selected); clicking an area selects it. */
export function AreasOverview({ areas, color, onSelect }: { areas: ContextArea[]; color: string; onSelect: (id: number) => void }) {
  const tiles = useMapConfig();
  const startCenter = useStartCenter();
  const all = useMemo(() => areas.flatMap(a => a.points), [areas]);
  return (
    <div className="poly-map-wrap">
      <MapContainer center={startCenter} zoom={11} className="poly-map tall">
        <MapStart />
        {tiles.data && <TileLayer url={tiles.data.tileUrl} attribution={tiles.data.attribution} maxZoom={19} />}
        <FitAll points={all} />
        {areas.map(a => (
          <Polygon key={a.id} positions={a.points} pathOptions={{ color, weight: 2, fillOpacity: .12 }}
            eventHandlers={{ click: () => onSelect(a.id) }}>
            <Tooltip sticky>{a.title}</Tooltip>
          </Polygon>
        ))}
      </MapContainer>
    </div>
  );
}

function FitAll({ points }: { points: Pt[] }) {
  const map = useMap();
  useEffect(() => {
    if (!points.length) return;
    const tItem = setTimeout(() => { map.invalidateSize(); map.fitBounds(L.latLngBounds(points), { padding: [20, 20], maxZoom: 15 }); }, 50);
    return () => clearTimeout(tItem);
  }, [points, map]);
  return null;
}

import { useEffect, useRef, useState } from "react";
import { StyleSheet } from "react-native";
import { WebView } from "react-native-webview";
import { effectiveTheme } from "../theme";
import { api, session } from "../api";

// Full-screen map: Leaflet in a web view with the same OSM tiles as the dispatcher map (no map key needed).
// The car (heading arrow), pins (A pickup, 1–3 stops, B destination) and the route line; it follows the car until the
// driver moves the map, then a "centre" tap (re-render with follow) brings it back.

// the package's default type parameter (undefined) makes its props `never` under strict TypeScript
const Web = WebView<object>;

export interface Pin { lat: number; lng: number; label: string; colour: string }

/** Heat map hexagons (corners) with their level 1–3. */
export interface HeatShape { corners: [number, number][]; level: number }

interface Props {
  me: { lat: number; lng: number; heading: number | null } | null;
  pins: Pin[];
  line: [number, number][] | null;
  /** Fit car + pins (when a ride starts) instead of following the car. */
  fitKey?: string;
  /** Height (px) of the panel over the bottom of the map: fit and centre in the part above it. */
  bottom: number;
  /** Busy areas under everything else; null = none. */
  heat?: HeatShape[] | null;
}

const html = (tiles: string, attribution: string, center: number[], dark: boolean) => `<!DOCTYPE html><html><head>
<meta name="viewport" content="width=device-width, initial-scale=1, maximum-scale=1">
<link rel="stylesheet" href="https://cdnjs.cloudflare.com/ajax/libs/leaflet/1.9.4/leaflet.min.css">
<script src="https://cdnjs.cloudflare.com/ajax/libs/leaflet/1.9.4/leaflet.min.js"></script>
<style>html,body,#map{height:100%;margin:0}${dark ? ".leaflet-tile-pane{filter:brightness(.8) contrast(1.05)}#map{background:#1a2230}" : ""}.leaflet-control-attribution{font-size:9px}
.car{width:34px;height:34px;display:flex;align-items:center;justify-content:center}
.car div{width:0;height:0;border-left:11px solid transparent;border-right:11px solid transparent;border-bottom:26px solid #2563eb;
 filter:drop-shadow(0 1px 2px rgba(0,0,0,.5))}
.dot{width:18px;height:18px;border-radius:9px;background:#2563eb;border:3px solid #fff;box-shadow:0 1px 4px rgba(0,0,0,.5)}
.pin{width:30px;height:30px;border-radius:15px;color:#fff;font:bold 15px/30px Arial;text-align:center;border:2px solid #fff;
 box-shadow:0 1px 4px rgba(0,0,0,.4)}</style></head><body><div id="map"></div><script>
var map=L.map('map',{zoomControl:false,attributionControl:true}).setView(${JSON.stringify(center)},13);
L.tileLayer(${JSON.stringify(tiles)},{maxZoom:19,attribution:${JSON.stringify(attribution)}}).addTo(map);
map.createPane('heat');map.getPane('heat').style.zIndex=350;map.getPane('heat').style.pointerEvents='none';
var heatLayer=L.layerGroup().addTo(map),HEAT=['#fde68a','#fb923c','#dc2626'];
window.heat=function(h){heatLayer.clearLayers();(h||[]).forEach(function(c){L.polygon(c.corners,{pane:'heat',stroke:false,fillColor:HEAT[c.level-1]||HEAT[0],fillOpacity:.38,interactive:false}).addTo(heatLayer);});};
var layer=L.layerGroup().addTo(map),car=null,follow=true,auto=false,fitKey=null;
map.on('dragstart',function(){if(!auto)follow=false});
function update(s){
  layer.clearLayers();
  var pts=[];
  if(s.line&&s.line.length>1){L.polyline(s.line,{color:'#2563eb',weight:6,opacity:.8}).addTo(layer);}
  s.pins.forEach(function(p){L.marker([p.lat,p.lng],{icon:L.divIcon({className:'',html:'<div class="pin" style="background:'+p.colour+'">'+p.label+'</div>',iconSize:[30,30],iconAnchor:[15,15]})}).addTo(layer);pts.push([p.lat,p.lng]);});
  if(s.me){
    var h=s.me.heading;
    var icon=h==null?L.divIcon({className:'',html:'<div class="dot"></div>',iconSize:[18,18],iconAnchor:[9,9]})
      :L.divIcon({className:'',html:'<div class="car" style="transform:rotate('+h+'deg)"><div></div></div>',iconSize:[34,34],iconAnchor:[17,17]});
    L.marker([s.me.lat,s.me.lng],{icon:icon,zIndexOffset:1000}).addTo(layer);pts.push([s.me.lat,s.me.lng]);
  }
  auto=true;
  var b=s.bottom||0;
  if(s.fitKey&&s.fitKey!==fitKey&&pts.length>1){fitKey=s.fitKey;follow=false;
    map.fitBounds(pts,{paddingTopLeft:[50,110],paddingBottomRight:[50,b+50],maxZoom:16,animate:false});}
  else if(s.recenter){follow=true;}
  if(follow&&s.me){var z=Math.max(map.getZoom(),15);
    // the car in the middle of the visible part (above the panel), not of the whole screen
    var c=map.unproject(map.project([s.me.lat,s.me.lng],z).add([0,(b-90)/2]),z);
    map.setView(c,z,{animate:true});}
  auto=false;
}
window.update=update;
document.addEventListener('message',function(e){update(JSON.parse(e.data))});
window.addEventListener('message',function(e){update(JSON.parse(e.data))});
</script></body></html>`;

export default function Map({ me, pins, line, fitKey, recenter, bottom, heat }: Props & { recenter?: number }) {
  const ref = useRef<InstanceType<typeof Web>>(null);
  const [tiles, setTiles] = useState<{ tileUrl: string; attribution: string; center?: number[] } | null>(null);
  const [ready, setReady] = useState(false);

  useEffect(() => {
    api<{ tileUrl: string; attribution: string; center?: number[] }>("/api/units/map-config")
      .then(setTiles)
      .catch(() => setTiles({ tileUrl: "https://tile.openstreetmap.org/{z}/{x}/{y}.png", attribution: "© OpenStreetMap contributors" }));
  }, []);

  const lastRecenter = useRef(recenter);
  useEffect(() => {
    if (!ready) return;
    const again = recenter !== lastRecenter.current;
    lastRecenter.current = recenter;
    const state = JSON.stringify({ me, pins, line, fitKey: fitKey ?? null, recenter: again, bottom });
    ref.current?.injectJavaScript(`window.update && window.update(${state}); true;`);
  }, [ready, me, pins, line, fitKey, recenter, bottom]);

  // the heat layer has its own update: the car moving every few seconds doesn't redraw the hexagons
  useEffect(() => {
    if (!ready) return;
    ref.current?.injectJavaScript(`window.heat && window.heat(${JSON.stringify(heat ?? [])}); true;`);
  }, [ready, heat]);

  if (!tiles) return null;
  return (
    <Web
      ref={ref}
      style={StyleSheet.absoluteFill}
      originWhitelist={["*"]}
      source={{ html: html(tiles.tileUrl, tiles.attribution, tiles.center?.length === 2 ? tiles.center : [46.0569, 14.5058], effectiveTheme() === "dark"), baseUrl: session.server || "https://localhost" }}
      onLoadEnd={() => setReady(true)}
      javaScriptEnabled
      setSupportMultipleWindows={false}
    />
  );
}

import { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState, useSyncExternalStore } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { auth } from "./api/client";
import { useNearest, useOpenRides, useUnits } from "./api/hooks";
import { Login } from "./components/Login";
import { Header } from "./components/Header";
import { RideBoard } from "./components/RideBoard";
import type { Draft, LatLng } from "./components/DispatchMap";
import { MapWindow } from "./components/MapWindow";
import { OrderForm } from "./components/OrderForm";
import { RideDetails } from "./components/RideDetails";
import { isAdminWindow, isDashboardWindow, isMapWindow, openMapWindow, send, useSync, type DispatchState } from "./sync";
import { TopNav } from "./components/TopNav";
// charts (recharts) are only loaded on the dashboard, keeping the call center bundle small
const Dashboard = lazy(() => import("./components/Dashboard").then(m => ({ default: m.Dashboard })));
import { Admin } from "./admin/Admin";

const PANEL_KEY = "taxi.dispatch.panelSide";

export type Drawer =
  | { kind: "none" }
  | { kind: "new" }
  | { kind: "edit"; rideId: number }
  | { kind: "ride"; rideId: number };

export function App() {
  const token = useSyncExternalStore(auth.subscribe, () => auth.token);
  const qc = useQueryClient();
  useEffect(() => { if (!token) qc.clear(); }, [token, qc]);
  // login / logout in the other window applies here too
  useSync(m => { if (m.type === "token") auth.set(m.token, true); });
  // a map window opened by hand (not from the call center) asks the call center window for its login
  useEffect(() => { if (!token && isMapWindow()) send({ type: "hello" }); }, [token]);

  if (!token) return <Login />;
  if (isAdminWindow()) return <Admin />;
  if (isDashboardWindow()) return <Suspense fallback={<p className="pad muted">Loading dashboard…</p>}><Dashboard /></Suspense>;
  return isMapWindow() ? <MapWindow /> : <CallCenter />;
}

/** Call center window: rides board + order form / ride details. The map runs in its own window (other monitor). */
function CallCenter() {
  const rides = useOpenRides();
  const units = useUnits();
  const [drawer, setDrawer] = useState<Drawer>({ kind: "none" });
  const [draft, setDraft] = useState<Draft | null>(null);
  const [pick, setPick] = useState<((p: LatLng) => void) | null>(null);
  const [mapLinked, setMapLinked] = useState(false);
  // order / ride panel on the left or right, remembered per browser
  const [panelLeft, setPanelLeft] = useState(() => { try { return localStorage.getItem(PANEL_KEY) === "left"; } catch { return false; } });
  const togglePanel = () => setPanelLeft(left => {
    try { localStorage.setItem(PANEL_KEY, left ? "right" : "left"); } catch { /* private mode */ }
    return !left;
  });

  const selectedId = drawer.kind === "ride" || drawer.kind === "edit" ? drawer.rideId : null;
  const selected = useMemo(() => rides.data?.find(r => r.id === selectedId), [rides.data, selectedId]);
  const nearest = useNearest(drawer.kind === "ride" ? selected : undefined);

  const openNew = useCallback(() => { setDrawer({ kind: "new" }); setPick(null); }, []);
  const close = useCallback(() => { setDrawer({ kind: "none" }); setDraft(null); setPick(null); }, []);
  const selectRide = useCallback((id: number) => { setDrawer({ kind: "ride", rideId: id }); setDraft(null); setPick(null); }, []);
  const startPick = useCallback((cb: (p: LatLng) => void) => {
    setPick(() => cb);
    if (!mapLinked) openMapWindow();
  }, [mapLinked]);

  // tell the map window what to show
  const state: DispatchState = useMemo(() => ({
    selectedRideId: drawer.kind === "ride" ? selectedId : null,
    nearest: drawer.kind === "ride" ? nearest.data ?? null : null,
    draft,
    picking: !!pick,
  }), [drawer.kind, selectedId, nearest.data, draft, pick]);
  const stateRef = useRef(state);
  stateRef.current = state;
  useEffect(() => { send({ type: "state", state }); }, [state]);

  useSync(m => {
    switch (m.type) {
      case "hello":
        setMapLinked(true);
        send({ type: "token", token: auth.token });
        send({ type: "state", state: stateRef.current });
        break;
      case "mapBye": setMapLinked(false); setPick(null); break;
      case "select": selectRide(m.rideId); break;
      case "pick": pick?.(m.point); setPick(null); break;
      case "cancelPick": setPick(null); break;
    }
  });
  // "bye" on close; on start it makes an already open map window say hello again (e.g. after reloading this one)
  useEffect(() => {
    const bye = () => send({ type: "bye" });
    window.addEventListener("beforeunload", bye);
    send({ type: "bye" }); // asks an open map window to say hello again
    return () => window.removeEventListener("beforeunload", bye);
  }, []);

  // F2 = new order, Esc = cancel picking on the map, else close the ride
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "F2") { e.preventDefault(); openNew(); }
      if (e.key === "Escape") { if (pick) setPick(null); else if (drawer.kind === "ride") close(); }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [openNew, close, pick, drawer.kind]);

  return (
    <div className={`layout call-center${panelLeft ? " panel-left" : ""}`}>
      <Header units={units.data} onNewOrder={openNew}>
        <button onClick={togglePanel} title={panelLeft ? "Move the order panel to the right" : "Move the order panel to the left"}>
          {panelLeft ? "Panel ⇥ right" : "⇤ Panel left"}
        </button>
        <button onClick={openMapWindow} title="Open the map on the other monitor">
          🗺 Map window{mapLinked ? <i className="linked" title="Map window connected" /> : null}
        </button>
        <TopNav showMap={false} />
      </Header>
      <aside className="board">
        <RideBoard rides={rides.data} loading={rides.isLoading} error={rides.error} selectedId={selectedId} onSelect={selectRide} />
      </aside>
      <section className="drawer">
        {pick && <p className="pick-banner">Click the address on the map screen · Esc to cancel</p>}
        {drawer.kind === "none" && <Idle onNewOrder={openNew} />}
        {drawer.kind === "new" && (
          <OrderForm key="new" onDraft={setDraft} onPickOnMap={startPick} picking={!!pick} onSaved={selectRide} onClose={close} />
        )}
        {drawer.kind === "edit" && (selected
          ? <OrderForm key={`edit-${selected.id}`} ride={selected} onDraft={setDraft} onPickOnMap={startPick}
              picking={!!pick} onSaved={selectRide} onClose={() => selectRide(selected.id)} />
          : <Gone onClose={close} />)}
        {drawer.kind === "ride" && (selected
          ? <RideDetails ride={selected} nearest={nearest} onEdit={() => setDrawer({ kind: "edit", rideId: selected.id })}
              onClose={close} />
          : rides.isLoading ? null : <Gone onClose={close} />)}
      </section>
    </div>
  );
}

function Idle({ onNewOrder }: { onNewOrder: () => void }) {
  return (
    <div className="panel idle">
      <p>Select a ride on the left or on the map, or</p>
      <button className="primary" onClick={onNewOrder}>+ New order <kbd>F2</kbd></button>
    </div>
  );
}

function Gone({ onClose }: { onClose: () => void }) {
  return (
    <div className="panel">
      <div className="panel-head"><h2>Ride closed</h2><button className="icon" onClick={onClose} aria-label="Close">×</button></div>
      <p className="muted">This ride is no longer open (finished, cancelled or archived).</p>
    </div>
  );
}

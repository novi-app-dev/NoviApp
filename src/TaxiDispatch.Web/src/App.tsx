import { useCallback, useEffect, useMemo, useState, useSyncExternalStore } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { auth } from "./api/client";
import { useNearest, useOpenRides, useUnits } from "./api/hooks";
import { Login } from "./components/Login";
import { Header } from "./components/Header";
import { RideBoard } from "./components/RideBoard";
import { DispatchMap, type Draft, type LatLng } from "./components/DispatchMap";
import { OrderForm } from "./components/OrderForm";
import { RideDetails } from "./components/RideDetails";

export type Drawer =
  | { kind: "none" }
  | { kind: "new" }
  | { kind: "edit"; rideId: number }
  | { kind: "ride"; rideId: number };

export function App() {
  const token = useSyncExternalStore(auth.subscribe, () => auth.token);
  const qc = useQueryClient();
  useEffect(() => { if (!token) qc.clear(); }, [token, qc]);
  return token ? <Dispatch /> : <Login />;
}

function Dispatch() {
  const rides = useOpenRides();
  const units = useUnits();
  const [drawer, setDrawer] = useState<Drawer>({ kind: "none" });
  const [draft, setDraft] = useState<Draft | null>(null);
  const [pick, setPick] = useState<((p: LatLng) => void) | null>(null);

  const selectedId = drawer.kind === "ride" || drawer.kind === "edit" ? drawer.rideId : null;
  const selected = useMemo(() => rides.data?.find(r => r.id === selectedId), [rides.data, selectedId]);
  const nearest = useNearest(drawer.kind === "ride" ? selected : undefined);

  const openNew = useCallback(() => setDrawer({ kind: "new" }), []);
  const close = useCallback(() => { setDrawer({ kind: "none" }); setDraft(null); setPick(null); }, []);
  const selectRide = useCallback((id: number) => { setDrawer({ kind: "ride", rideId: id }); setDraft(null); setPick(null); }, []);

  // F2 = new order, Esc = cancel picking on the map, else close the drawer
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "F2") { e.preventDefault(); openNew(); }
      if (e.key === "Escape") { if (pick) setPick(null); else if (drawer.kind === "ride") close(); }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [openNew, close, pick, drawer.kind]);

  return (
    <div className={`layout${drawer.kind === "none" ? "" : " with-drawer"}`}>
      <Header units={units.data} onNewOrder={openNew} />
      <aside className="board">
        <RideBoard rides={rides.data} loading={rides.isLoading} error={rides.error} selectedId={selectedId} onSelect={selectRide} />
      </aside>
      <main className="map-area">
        <DispatchMap
          units={units.data?.units ?? []}
          rides={rides.data ?? []}
          selected={drawer.kind === "ride" ? selected : undefined}
          nearest={drawer.kind === "ride" ? nearest.data : undefined}
          draft={draft}
          picking={!!pick}
          onPick={p => { pick?.(p); setPick(null); }}
          onSelectRide={selectRide}
        />
      </main>
      {drawer.kind !== "none" && (
        <section className="drawer">
          {drawer.kind === "new" && (
            <OrderForm key="new" onDraft={setDraft} onPickOnMap={cb => setPick(() => cb)} picking={!!pick}
              onSaved={selectRide} onClose={close} />
          )}
          {drawer.kind === "edit" && (selected
            ? <OrderForm key={`edit-${selected.id}`} ride={selected} onDraft={setDraft} onPickOnMap={cb => setPick(() => cb)}
                picking={!!pick} onSaved={selectRide} onClose={() => selectRide(selected.id)} />
            : <Gone onClose={close} />)}
          {drawer.kind === "ride" && (selected
            ? <RideDetails ride={selected} nearest={nearest} onEdit={() => setDrawer({ kind: "edit", rideId: selected.id })}
                onClose={close} />
            : rides.isLoading ? null : <Gone onClose={close} />)}
        </section>
      )}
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

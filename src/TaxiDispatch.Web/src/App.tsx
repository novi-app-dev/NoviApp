import { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState, useSyncExternalStore } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { auth } from "./api/client";
import { useNearest, useOpenRides, useUnits } from "./api/hooks";
import { useLive, type LiveCall } from "./api/live";
import { IncomingCalls } from "./components/IncomingCalls";
import { AreaStripToggles, AreaStrips } from "./components/StandStrip";
import { OfferAlerts } from "./components/OfferAlerts";
import { RatingAlerts } from "./components/RatingAlerts";
import { DocumentWarnings } from "./components/DocumentWarnings";
import { Login } from "./components/Login";
import { Header } from "./components/Header";
import { RideBoard } from "./components/RideBoard";
import type { Draft, LatLng } from "./components/DispatchMap";
import { MapWindow } from "./components/MapWindow";
import { OrderForm } from "./components/OrderForm";
import { RideDetails } from "./components/RideDetails";
import { Dialog } from "./components/Dialog";
import {
  CALL_CENTER_PATH, isAdminWindow, isDashboardWindow, isMapWindow, isRidesWindow, isStatementsWindow, openMapWindow, send, useSync,
  type DispatchState,
} from "./sync";
import { TopNav } from "./components/TopNav";
import { InvoiceButton } from "./components/InvoiceButton";
import { RideEmailLine } from "./components/RideEmail";
import { RidePrice } from "./components/RidePrice";
import { api } from "./api/client";
import type { Ride } from "./api/types";
// charts (recharts) are only loaded on the dashboard, keeping the call center bundle small
const Dashboard = lazy(() => import("./components/Dashboard").then(m => ({ default: m.Dashboard })));
// ride search and company statements are separate pages, loaded only there
const RideSearch = lazy(() => import("./components/RideSearch").then(m => ({ default: m.RideSearch })));
const Statements = lazy(() => import("./components/Statements").then(m => ({ default: m.Statements })));
// partner portal (internal / external partners only see this page)
const Partner = lazy(() => import("./partner/Partner").then(m => ({ default: m.Partner })));
import { Admin } from "./admin/Admin";
import { isPartner, isPartnerWindow, PARTNER_PATH } from "./partnerRoles";

import { t } from "./i18n";
export type Drawer =
  | { kind: "none" }
  | { kind: "new"; call?: LiveCall }
  | { kind: "edit"; rideId: number }
  | { kind: "ride"; rideId: number };

export function App() {
  const token = useSyncExternalStore(auth.subscribe, () => auth.token);
  const qc = useQueryClient();
  useEffect(() => { if (!token) qc.clear(); }, [token, qc]);
  useLive(qc);
  // login / logout in the other window applies here too
  useSync(m => { if (m.type === "token") auth.set(m.token, true); });
  // a map window opened by hand (not from the call center) asks the call center window for its login
  useEffect(() => { if (!token && isMapWindow()) send({ type: "hello" }); }, [token]);

  if (!token) return <Login />;
  if (isPartner()) {
    if (!isPartnerWindow()) { location.replace(PARTNER_PATH); return null; }
    return <Suspense fallback={<p className="pad muted">{t("Loading…")}</p>}><Partner /></Suspense>;
  }
  if (isPartnerWindow()) { location.replace(CALL_CENTER_PATH); return null; }
  if (isAdminWindow()) return <Admin />;
  if (isDashboardWindow()) return <Suspense fallback={<p className="pad muted">{t("Loading dashboard…")}</p>}><Dashboard /></Suspense>;
  if (isRidesWindow()) return <Suspense fallback={<p className="pad muted">{t("Loading…")}</p>}><RideSearch /></Suspense>;
  if (isStatementsWindow()) return <Suspense fallback={<p className="pad muted">{t("Loading…")}</p>}><Statements /></Suspense>;
  return isMapWindow() ? <MapWindow /> : <CallCenter />;
}

/**
 * Call center window: full-width rides board; new order (F2) and ride details open in a dialog over it.
 * The map runs in its own window (other monitor).
 */
function CallCenter() {
  const rides = useOpenRides();
  const units = useUnits();
  const [drawer, setDrawer] = useState<Drawer>({ kind: "none" });
  const [draft, setDraft] = useState<Draft | null>(null);
  const [pick, setPick] = useState<((p: LatLng) => void) | null>(null);
  const [mapLinked, setMapLinked] = useState(false);

  const selectedId = drawer.kind === "ride" || drawer.kind === "edit" ? drawer.rideId : null;
  const selected = useMemo(() => rides.data?.find(r => r.id === selectedId), [rides.data, selectedId]);
  const nearest = useNearest(drawer.kind === "ride" ? selected : undefined);

  const openNew = useCallback(() => { setDrawer({ kind: "new" }); setPick(null); }, []);
  // a phone call opens the order form unless an order is being typed or edited (that one is never thrown away)
  const drawerRef = useRef(drawer);
  drawerRef.current = drawer;
  const openCall = useCallback((call: LiveCall) => {
    if (drawerRef.current.kind === "new" || drawerRef.current.kind === "edit") return false;
    setDrawer({ kind: "new", call }); setPick(null);
    return true;
  }, []);
  const close = useCallback(() => { setDrawer({ kind: "none" }); setDraft(null); setPick(null); }, []);
  const selectRide = useCallback((id: number) => { setDrawer({ kind: "ride", rideId: id }); setDraft(null); setPick(null); }, []);
  // a click on the order form's own map while picking (same as a click on the map screen)
  const mapPick = useCallback((p: LatLng) => { pick?.(p); setPick(null); }, [pick]);
  // 📍: the next click on the form map (or on the map screen, if open) sets the address
  const startPick = useCallback((cb: (p: LatLng) => void) => setPick(() => cb), []);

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

  // F2 = new order, Esc = cancel picking on the map, else close the ride; the order form closes on Esc twice within
  // a second (user's choice; like Cancel: a new order is dropped, an edit goes back to the ride). An Esc that a field
  // used itself (closing a suggestion list) doesn't count.
  const lastEsc = useRef(0);
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "F2") { e.preventDefault(); openNew(); }
      if (e.key !== "Escape") return;
      if (pick) { setPick(null); lastEsc.current = 0; return; }
      if (drawer.kind === "ride") { close(); return; }
      if (drawer.kind !== "new" && drawer.kind !== "edit") return;
      const now = Date.now();
      if (now - lastEsc.current > 1000) { lastEsc.current = now; return; }
      lastEsc.current = 0;
      if (drawer.kind === "edit") selectRide(drawer.rideId); else close();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [openNew, close, selectRide, pick, drawer]);

  return (
    <div className="layout call-center">
      <Header units={units.data} onNewOrder={openNew}>
        <button onClick={openMapWindow} title={t("Open the map on the other monitor")}>
          {t("🗺 Map window")}{mapLinked ? <i className="linked" title={t("Map window connected")} /> : null}
        </button>
        <AreaStripToggles />
        <DocumentWarnings />
        <TopNav showMap={false} />
      </Header>
      <IncomingCalls onOpen={openCall} />
      <AreaStrips />
      <OfferAlerts />
      <RatingAlerts />
      <aside className="board">
        <RideBoard rides={rides.data} loading={rides.isLoading} error={rides.error} selectedId={selectedId} onSelect={selectRide} />
      </aside>
      {/* new order / ride details in a dialog over the full-width board; an order being typed only closes via its own buttons */}
      {drawer.kind !== "none" && (
        <Dialog label={drawer.kind === "new" ? t("New order") : drawer.kind === "edit" ? t("Edit ride") : t("Ride details")}
          onBackdrop={drawer.kind === "ride" && !pick ? close : undefined} wide={drawer.kind !== "ride"}>
          {pick && <p className="pick-banner">{t("Click the address on the map")}{mapLinked ? t(" (here or on the map screen)") : ""} {t("· Esc to cancel")}</p>}
          {drawer.kind === "new" && (
            <OrderForm key={`new-${drawer.call?.callId ?? 0}`} call={drawer.call} onDraft={setDraft} onPickOnMap={startPick} picking={!!pick} onMapPick={mapPick} onSaved={selectRide} onClose={close}
              onOpenRide={selectRide} />
          )}
          {drawer.kind === "edit" && (selected
            ? <OrderForm key={`edit-${selected.id}`} ride={selected} onDraft={setDraft} onPickOnMap={startPick} onOpenRide={selectRide}
                picking={!!pick} onMapPick={mapPick} onSaved={selectRide} onClose={() => selectRide(selected.id)} />
            : <Gone rideId={selectedId ?? undefined} onClose={close} />)}
          {drawer.kind === "ride" && (selected
            ? <RideDetails ride={selected} nearest={nearest} onEdit={() => setDrawer({ kind: "edit", rideId: selected.id })}
                onClose={close} />
            : rides.isLoading ? null : <Gone rideId={selectedId ?? undefined} onClose={close} />)}
        </Dialog>
      )}
    </div>
  );
}

/** The ride left the board (completed, cancelled, archived); a completed one offers its invoice PDF. */
function Gone({ rideId, onClose }: { rideId?: number; onClose: () => void }) {
  const ride = useQuery({
    queryKey: ["rides", "gone", rideId], enabled: rideId != null, retry: false,
    queryFn: () => api<Ride>(`/api/rides/${rideId}`),
  });
  const r = ride.data;
  return (
    <div className="panel">
      <div className="panel-head"><h2>{r?.status === "Completed" ? t("Ride #{id} completed", { id: r.id }) : t("Ride closed")}</h2><button className="icon" onClick={onClose} aria-label={t("Close")}>×</button></div>
      {r?.status === "Completed" ? (
        <>
          <p>{r.pickupAddress}{r.destinationAddress ? ` → ${r.destinationAddress}` : ""}</p>
          <p><b><RidePrice status={r.status} finalPrice={r.finalPrice} estimatedPriceMin={r.estimatedPriceMin} estimatedPriceMax={r.estimatedPriceMax} /></b></p>
          {(r.companyId != null || r.mobileUserId != null) && <RideEmailLine rideId={r.id} company={r.companyId != null} appUser={r.mobileUserId != null} />}
          <div className="actions"><InvoiceButton rideId={r.id} /><button type="button" onClick={onClose}>{t("Close")}</button></div>
        </>
      ) : <p className="muted">{t("This ride is no longer open (finished, cancelled or archived).")}</p>}
    </div>
  );
}

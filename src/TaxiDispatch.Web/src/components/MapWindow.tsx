import { t } from "../i18n";
import { useEffect, useMemo, useState } from "react";
import { useOpenRides, useUnits } from "../api/hooks";
import { send, useSync, type DispatchState } from "../sync";
import { DispatchMap } from "./DispatchMap";
import { Header } from "./Header";

const EMPTY: DispatchState = { selectedRideId: null, nearest: null, draft: null, picking: false };

/**
 * Map window (/dispatch/map) for the second monitor: live cars, open rides, and whatever the call center window
 * is working on (selected ride with nearest cars, the order being typed). Clicks go back to the call center window.
 */
export function MapWindow() {
  const rides = useOpenRides();
  const units = useUnits();
  const [state, setState] = useState<DispatchState>(EMPTY);
  const [linked, setLinked] = useState(false);

  useSync(m => {
    if (m.type === "state") { setState(m.state); setLinked(true); }
    if (m.type === "bye") { setState(EMPTY); setLinked(false); send({ type: "hello" }); }
  });
  useEffect(() => {
    send({ type: "hello" });
    const bye = () => send({ type: "mapBye" });
    window.addEventListener("beforeunload", bye);
    return () => window.removeEventListener("beforeunload", bye);
  }, []);
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === "Escape" && state.picking) send({ type: "cancelPick" }); };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [state.picking]);

  const selected = useMemo(() => rides.data?.find(r => r.id === state.selectedRideId), [rides.data, state.selectedRideId]);

  return (
    <div className="layout map-window">
      <Header units={units.data}>
        <span className={`link-state${linked ? " on" : ""}`}>
          {linked ? t("Linked to call center") : t("Call center window not open")}
        </span>
      </Header>
      <main className="map-area">
        <DispatchMap
          units={units.data?.units ?? []}
          rides={rides.data ?? []}
          selected={selected}
          nearest={state.nearest ?? undefined}
          draft={state.draft}
          picking={state.picking}
          onPick={point => send({ type: "pick", point })}
          onSelectRide={rideId => send({ type: "select", rideId })}
        />
      </main>
    </div>
  );
}

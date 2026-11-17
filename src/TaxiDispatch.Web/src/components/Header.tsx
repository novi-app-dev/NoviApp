import type { ReactNode } from "react";
import { auth } from "../api/client";
import { useLiveConnected } from "../api/live";
import type { UnitsResponse } from "../api/types";
import { time, UNIT_STATUSES } from "../format";

interface Props {
  units: UnitsResponse | undefined;
  onNewOrder?: () => void; // call center window only
  children?: ReactNode;    // window-specific buttons / status
}

export function Header({ units, onNewOrder, children }: Props) {
  const user = auth.user();
  const live = useLiveConnected();
  const counts: Record<string, number> = {};
  for (const u of units?.units ?? []) counts[u.statusName] = (counts[u.statusName] ?? 0) + 1;

  let feed = "…";
  if (units) feed = units.feedOk ? `Cars ${time(units.fetchedAt)}`
    : units.fetchedAt ? `Car feed down since ${time(units.failingSince)}` : "Car feed not available";

  return (
    <header className="top">
      <h1>TaxiDispatch</h1>
      {onNewOrder && <button className="primary" onClick={onNewOrder} title="F2">+ New order <kbd>F2</kbd></button>}
      {children}
      <div className="counts">
        {UNIT_STATUSES.filter(([s]) => s !== "unknown" || counts[s]).map(([s, label]) => (
          <span key={s} title={label}><i className={`dot ${s}`} />{label} <b>{counts[s] ?? 0}</b></span>
        ))}
      </div>
      <span className={`feed${units && !units.feedOk ? " down" : ""}`}>{feed}</span>
      <span className={`live${live ? " on" : ""}`} title={live ? "Live updates connected" : "Live updates down: refreshing every 5 s"}>
        <i className="dot" />{live ? "Live" : "Polling"}
      </span>
      <span className="user">{user?.name}</span>
      <button onClick={() => auth.set(null)}>Log out</button>
    </header>
  );
}

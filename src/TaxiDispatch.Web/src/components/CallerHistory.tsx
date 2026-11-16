import { useQuery } from "@tanstack/react-query";
import { api, q } from "../api/client";
import type { Paged, Ride } from "../api/types";
import { dateTime, RIDE_STATUS_LABEL } from "../format";

const OPEN = new Set(["Ordered", "Assigned", "PickedUp"]);
const SHOW = 1; // only the most relevant ride: an active one, else the latest

interface Props {
  phone: string;                 // the number as looked up (empty = nothing yet)
  lastCallAt: string | null;     // from the phone lookup
  exceptRideId?: number;         // the ride being edited
  onOpenRide: (rideId: number) => void;
}

/**
 * Top of the order form: when this number last called, and its last ride with its status.
 * A ride that is still active is shown instead of older ones (the caller probably asks about it), with a button to open it.
 */
export function CallerHistory({ phone, lastCallAt, exceptRideId, onOpenRide }: Props) {
  const enabled = phone.replace(/\D/g, "").length >= 6;
  const rides = useQuery({
    queryKey: ["caller-rides", phone],
    queryFn: () => api<Paged<Ride>>(`/api/rides?${q({ phone, pageSize: 20 })}`),
    enabled,
    staleTime: 15000,
  });
  if (!enabled) return null;

  const list = (rides.data?.items ?? []).filter(r => r.id !== exceptRideId)
    // active first, then the newest
    .sort((a, b) => Number(OPEN.has(b.status)) - Number(OPEN.has(a.status))
      || (b.pickupAt ?? b.createdAt).localeCompare(a.pickupAt ?? a.createdAt));
  const active = list.filter(r => OPEN.has(r.status)).length;

  return (
    <section className="caller-history" aria-label="This caller's rides">
      <div className="caller-history-head">
        <span>Last call: <b>{lastCallAt ? dateTime(lastCallAt) : "—"}</b></span>
        {rides.data && <span className="muted small">{rides.data.total} ride{rides.data.total === 1 ? "" : "s"} from this number</span>}
        {active > 0 && <span className="chip active-chip">{active} active</span>}
      </div>
      {rides.data && list.length === 0 && <p className="muted small">No earlier rides from this number.</p>}
      {list.length > 0 && (
        <ul>
          {list.slice(0, SHOW).map(r => (
            <li key={r.id} className={OPEN.has(r.status) ? "active" : ""}>
              <span className={`status ${r.status}`}>{RIDE_STATUS_LABEL[r.status]}</span>
              <span className="when">{dateTime(r.pickupAt ?? r.createdAt)}</span>
              <span className="route">#{r.id} {r.pickupAddress}{r.destinationAddress ? ` → ${r.destinationAddress}` : ""}
                {r.driver && <span className="muted"> · {r.vehicle ?? ""} {r.driver}</span>}
                {r.status === "Cancelled" && r.cancelReason && <span className="muted"> · {r.cancelReason}</span>}</span>
              {OPEN.has(r.status) && <button type="button" onClick={() => onOpenRide(r.id)}>Open ride</button>}
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

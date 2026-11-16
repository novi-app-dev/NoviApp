import { useEffect, useState } from "react";
import type { Ride, RideStatus } from "../api/types";
import { isPrebooked, minutesSince, rideWho, time } from "../format";

const GROUPS: [RideStatus, string][] = [["Ordered", "Waiting for a car"], ["Assigned", "Car on the way"], ["PickedUp", "With passenger"]];
const LATE_MIN = 5;

interface Props {
  rides: Ride[] | undefined;
  loading: boolean;
  error: Error | null;
  selectedId: number | null;
  onSelect: (id: number) => void;
}

/** Open rides in three groups. Waiting time turns red after 5 minutes without a car. */
export function RideBoard({ rides, loading, error, selectedId, onSelect }: Props) {
  const [now, setNow] = useState(Date.now());
  useEffect(() => { const t = setInterval(() => setNow(Date.now()), 15000); return () => clearInterval(t); }, []);

  if (loading) return <p className="muted pad">Loading rides…</p>;
  if (error && !rides) return <p className="error pad">{error.message}</p>;

  return (
    <>
      {GROUPS.map(([status, title]) => {
        const list = (rides ?? []).filter(r => r.status === status);
        return (
          <section key={status} className="group">
            <h2><span className={`pin-dot ${status}`} />{title} <span className="count">{list.length}</span></h2>
            {list.length === 0 && <p className="muted empty">None</p>}
            {list.map(r => <RideCard key={r.id} ride={r} now={now} selected={r.id === selectedId} onSelect={onSelect} />)}
          </section>
        );
      })}
    </>
  );
}

function RideCard({ ride: r, now, selected, onSelect }: { ride: Ride; now: number; selected: boolean; onSelect: (id: number) => void }) {
  const prebooked = isPrebooked(r);
  const dueAt = r.pickupAt ?? r.createdAt;
  const waiting = r.status === "Ordered" && new Date(dueAt).getTime() <= now ? minutesSince(dueAt, now) : null;
  let when: string;
  if (r.status === "Ordered") when = prebooked && new Date(dueAt).getTime() > now ? `at ${time(dueAt)}` : `${waiting} min`;
  else if (r.status === "Assigned") when = `assigned ${time(r.assignedAt)}`;
  else when = `since ${time(r.pickedUpAt)}`;

  return (
    <button className={`card${selected ? " selected" : ""}`} onClick={() => onSelect(r.id)}>
      <div className="card-top">
        <b>#{r.id}</b>
        <span className="who">{rideWho(r)}</span>
        <span className={`when${waiting != null && waiting >= LATE_MIN ? " late" : ""}${prebooked ? " prebooked" : ""}`}>{when}</span>
      </div>
      <div className="addr">{r.pickupAddress}</div>
      {r.destinationAddress && <div className="addr dest">→ {r.destinationAddress}</div>}
      <div className="card-bottom">
        {r.driver && <span className="car">{r.vehicle ?? "no car"} · {r.driver}</span>}
        {r.passengers > 1 && <span className="chip">{r.passengers} pax</span>}
        {r.specialRequests.map(c => <span key={c.id} className="chip">{c.name}</span>)}
      </div>
    </button>
  );
}

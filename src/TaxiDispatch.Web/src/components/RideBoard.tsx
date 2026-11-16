import { useEffect, useState } from "react";
import type { Ride, RideStatus } from "../api/types";
import { dayLabel, isPrebooked, isUpcomingPrebooking, minutesSince, PREBOOK_LEAD_MIN, rideWho, time } from "../format";

const GROUPS: [RideStatus, string][] = [["Ordered", "Waiting for a car"], ["Assigned", "Car on the way"], ["PickedUp", "With passenger"]];
const LATE_MIN = 5;

interface Props {
  rides: Ride[] | undefined;
  loading: boolean;
  error: Error | null;
  selectedId: number | null;
  onSelect: (id: number) => void;
}

/**
 * Open rides in four groups: waiting for a car (red after 5 minutes), car on the way, with passenger, and pre-booked
 * (pickup more than 30 minutes ahead, by pickup time and day). A pre-booking joins "waiting" 30 minutes before pickup.
 */
export function RideBoard({ rides, loading, error, selectedId, onSelect }: Props) {
  const [now, setNow] = useState(Date.now());
  useEffect(() => { const t = setInterval(() => setNow(Date.now()), 15000); return () => clearInterval(t); }, []);

  if (loading) return <p className="muted pad">Loading rides…</p>;
  if (error && !rides) return <p className="error pad">{error.message}</p>;

  const all = rides ?? [];
  const upcoming = all.filter(r => isUpcomingPrebooking(r, now))
    .sort((a, b) => a.pickupAt!.localeCompare(b.pickupAt!));
  const current = all.filter(r => !isUpcomingPrebooking(r, now));

  return (
    <>
      {GROUPS.map(([status, title]) => {
        const list = current.filter(r => r.status === status);
        return (
          <section key={status} className="group">
            <h2><span className={`pin-dot ${status}`} />{title} <span className="count">{list.length}</span></h2>
            {list.length === 0 && <p className="muted empty">None</p>}
            {list.map(r => <RideCard key={r.id} ride={r} now={now} selected={r.id === selectedId} onSelect={onSelect} />)}
          </section>
        );
      })}
      <section className="group prebooked-group">
        <h2 title={`Shown here until ${PREBOOK_LEAD_MIN} minutes before pickup`}>
          <span className="pin-dot prebook" />Pre-booked <span className="count">{upcoming.length}</span>
        </h2>
        {upcoming.length === 0 && <p className="muted empty">None</p>}
        {upcoming.map((r, i) => {
          const day = dayLabel(r.pickupAt!, now);
          const newDay = i === 0 || dayLabel(upcoming[i - 1].pickupAt!, now) !== day;
          return (
            <div key={r.id}>
              {newDay && <h3 className="day">{day}</h3>}
              <RideCard ride={r} now={now} selected={r.id === selectedId} onSelect={onSelect} />
            </div>
          );
        })}
      </section>
    </>
  );
}

function RideCard({ ride: r, now, selected, onSelect }: { ride: Ride; now: number; selected: boolean; onSelect: (id: number) => void }) {
  const prebooked = isPrebooked(r);
  const upcoming = isUpcomingPrebooking(r, now);
  const dueAt = r.pickupAt ?? r.createdAt;
  const inFuture = new Date(dueAt).getTime() > now;
  const waiting = r.status === "Ordered" && !inFuture ? minutesSince(dueAt, now) : null;
  let when: string;
  if (upcoming) when = time(dueAt);
  // pickup still ahead (within 30 min): its time and how soon; once due: minutes waiting
  else if (r.status === "Ordered") when = inFuture ? `at ${time(dueAt)} (in ${Math.ceil((new Date(dueAt).getTime() - now) / 60000)} min)` : `${waiting} min`;
  else if (r.status === "Assigned") when = prebooked ? `pickup ${time(dueAt)}` : `assigned ${time(r.assignedAt)}`;
  else when = `since ${time(r.pickedUpAt)}`;

  return (
    <button className={`card${selected ? " selected" : ""}`} onClick={() => onSelect(r.id)}>
      <div className="card-top">
        <b>#{r.id}</b>
        <span className="who">{rideWho(r)}</span>
        <span className={`when${waiting != null && waiting >= LATE_MIN ? " late" : ""}${prebooked || inFuture ? " prebooked" : ""}`}>{when}</span>
      </div>
      <div className="addr">{r.pickupAddress}</div>
      {r.destinationAddress && <div className="addr dest">→ {r.destinationAddress}</div>}
      <div className="card-bottom">
        {r.driver && <span className="car">{r.vehicle ?? "no car"} · {r.driver}</span>}
        {upcoming && !r.driver && <span className="car">no car yet</span>}
        {r.passengers > 1 && <span className="chip">{r.passengers} passengers</span>}
        {r.specialRequests.map(c => <span key={c.id} className="chip">{c.name}</span>)}
      </div>
    </button>
  );
}

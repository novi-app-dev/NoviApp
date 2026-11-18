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
  // one search text per list
  const [search, setSearch] = useState<Record<string, string>>({});
  const setFor = (key: string) => (text: string) => setSearch(s => ({ ...s, [key]: text }));

  if (loading) return <p className="muted pad">Loading rides…</p>;
  if (error && !rides) return <p className="error pad">{error.message}</p>;

  const all = rides ?? [];
  const upcomingAll = all.filter(r => isUpcomingPrebooking(r, now))
    .sort((a, b) => a.pickupAt!.localeCompare(b.pickupAt!));
  const upcoming = upcomingAll.filter(r => matches(r, search.prebooked ?? ""));
  const current = all.filter(r => !isUpcomingPrebooking(r, now));

  return (
    <>
      {GROUPS.map(([status, title]) => {
        const listAll = current.filter(r => r.status === status);
        const text = search[status] ?? "";
        const list = listAll.filter(r => matches(r, text));
        return (
          <section key={status} className="group">
            <GroupHead title={title} dot={status} shown={list.length} total={listAll.length} text={text} onText={setFor(status)} />
            {list.length === 0 && <p className="muted empty">{text ? "No match" : "None"}</p>}
            {list.map(r => <RideCard key={r.id} ride={r} now={now} selected={r.id === selectedId} onSelect={onSelect} />)}
          </section>
        );
      })}
      <section className="group prebooked-group">
        <GroupHead title="Pre-booked" dot="prebook" shown={upcoming.length} total={upcomingAll.length} text={search.prebooked ?? ""}
          onText={setFor("prebooked")} hint={`Shown here until ${PREBOOK_LEAD_MIN} minutes before pickup`} />
        {upcoming.length === 0 && <p className="muted empty">{search.prebooked ? "No match" : "None"}</p>}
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

/** List heading with its count and a search field; both stay on top while the list scrolls. */
function GroupHead({ title, dot, shown, total, text, onText, hint }: {
  title: string; dot: string; shown: number; total: number; text: string; onText: (t: string) => void; hint?: string;
}) {
  return (
    <div className="group-head">
      <h2 title={hint}>
        <span className={`pin-dot ${dot}`} />{title}
        <span className="count">{text ? `${shown} / ${total}` : total}</span>
      </h2>
      <input type="search" className="group-search" placeholder="Search…" value={text} aria-label={`Search ${title}`}
        onChange={e => onText(e.target.value)} onKeyDown={e => { if (e.key === "Escape") { e.stopPropagation(); onText(""); } }} />
    </div>
  );
}

/**
 * Every word must appear somewhere in the ride: number, passenger, client, company, phone, addresses, car, driver,
 * special requests, note. Digits also match the phone in local form (041 123 456 ⇄ +38641123456).
 */
export function matches(r: Ride, text: string) {
  const words = text.toLowerCase().split(/\s+/).filter(Boolean);
  if (!words.length) return true;
  const hay = [`#${r.id}`, r.passengerName, r.client, r.company, r.passengerPhone, r.pickupAddress, r.destinationAddress,
    r.driver, r.driverNumber, r.vehicle, r.note, r.zone, r.stand, ...r.specialRequests.map(c => c.name)].filter(Boolean).join(" ").toLowerCase();
  const digits = (r.passengerPhone ?? "").replace(/\D/g, "");
  const localDigits = digits.replace(/^386/, "0");
  const phoneQuery = text.replace(/\D/g, "");
  if (phoneQuery.length >= 3 && /^[\d\s+/()-]+$/.test(text.trim()) && (digits.includes(phoneQuery) || localDigits.includes(phoneQuery))) return true;
  return words.every(w => hay.includes(w));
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
        {r.zone && <span className="chip zone" title={r.stand ? `Stand ${r.stand}` : undefined}>{r.zone}</span>}
        {r.passengers > 1 && <span className="chip">{r.passengers} passengers</span>}
        {r.specialRequests.map(c => <span key={c.id} className="chip">{c.name}</span>)}
      </div>
    </button>
  );
}

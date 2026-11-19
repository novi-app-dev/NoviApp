import { useEffect, useRef, useState } from "react";
import { useStandQueues } from "../api/hooks";
import type { StandQueue } from "../api/types";

import { t } from "../i18n";
/** "S - BTC" → "BTC": the old system prefixes every stand with "S - ". */
export const shortStand = (title: string) => title.replace(/^S\s*-\s*/i, "");

/**
 * Call center: one chip per taxi stand with the number of free cars waiting there; click a chip for the queue
 * (first in line first). Refreshed with the cars (live push / polling).
 */
export function StandStrip() {
  const queues = useStandQueues();
  const [open, setOpen] = useState<number | null>(null);
  const ref = useRef<HTMLDivElement>(null);

  // click outside / Esc closes the list
  useEffect(() => {
    if (open == null) return;
    const onDown = (e: MouseEvent) => { if (!ref.current?.contains(e.target as Node)) setOpen(null); };
    const onKey = (e: KeyboardEvent) => { if (e.key === "Escape") setOpen(null); };
    document.addEventListener("mousedown", onDown);
    document.addEventListener("keydown", onKey);
    return () => { document.removeEventListener("mousedown", onDown); document.removeEventListener("keydown", onKey); };
  }, [open]);

  if (!queues.data?.length) return null;
  const waiting = queues.data.reduce((n, s) => n + s.cars.length, 0);
  const current = queues.data.find(s => s.standId === open);

  return (
    <div className="stand-strip" ref={ref} aria-label={t("Taxi stands")}>
      <span className="muted small stand-strip-label">{t("Stands · {n} waiting", { n: waiting })}</span>
      {queues.data.map(s => (
        <button key={s.standId} type="button" aria-expanded={open === s.standId}
          className={`stand-chip${s.cars.length ? "" : " idle"}${open === s.standId ? " on" : ""}`}
          title={s.title} onClick={() => setOpen(o => (o === s.standId ? null : s.standId))}>
          {shortStand(s.title)} <b>{s.cars.length}</b>
        </button>
      ))}
      {current && <QueueList queue={current} />}
    </div>
  );
}

export function QueueList({ queue }: { queue: StandQueue }) {
  return (
    <div className="stand-queue" role="dialog" aria-label={t("Queue at {stand}", { stand: queue.title })}>
      <b>{queue.title}</b>
      {queue.cars.length === 0 ? <p className="muted small">{t("No car waiting.")}</p> : (
        <ol>
          {queue.cars.map(c => (
            <li key={c.feedId}>
              <b>{c.title}</b>
              <span>{c.vehicle?.registration ?? <span className="muted">{t("unknown car")}</span>}</span>
              <span>{c.driver?.name ?? <span className="muted">{t("no driver")}</span>}</span>
              <span className="muted">{t("{n} min", { n: c.waitingMin })}</span>
            </li>
          ))}
        </ol>
      )}
    </div>
  );
}

import { useEffect, useRef, useState, useSyncExternalStore } from "react";
import { useCallCenterSetting, useStandQueues, useZoneQueues } from "../api/hooks";
import { areaMatches } from "../standLabels";
import type { StandQueue } from "../api/types";

import { t } from "../i18n";
/** "S - BTC" → "BTC": the old system prefixes every stand with "S - ". */
export const shortStand = (title: string) => title.replace(/^S\s*-\s*/i, "");

/**
 * Call center: one chip per taxi stand (or zone) with the number of free cars waiting there; click a chip for the queue
 * (first in line first). Refreshed with the cars (live push / polling). Shown only when its admin switch is on
 * (System settings → Call center). At most 2 lines of chips (the rest scrolls); the search box filters them.
 */
export function AreaStrip({ kind }: { kind: "stands" | "zones" }) {
  const stands = useStandQueues();
  const zones = useZoneQueues(kind === "zones");
  const queues = kind === "stands" ? stands : zones;
  const [open, setOpen] = useState<number | null>(null);
  const [query, setQuery] = useState("");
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
  const shown = queues.data.filter(s => areaMatches(s.title, query));
  const current = queues.data.find(s => s.standId === open);

  return (
    <div className={`stand-strip ${kind}`} ref={ref} aria-label={kind === "stands" ? t("Taxi stands") : t("Zones")}>
      <span className="muted small stand-strip-label">
        {kind === "stands" ? t("Stands · {n} waiting", { n: waiting }) : t("Zones · {n} free", { n: waiting })}
      </span>
      <input className="area-search" type="search" value={query} placeholder={t("Search…")}
        aria-label={kind === "stands" ? t("Search stands") : t("Search zones")}
        onChange={e => setQuery(e.target.value)}
        onKeyDown={e => { if (e.key === "Escape" && query) { e.stopPropagation(); setQuery(""); } }} />
      <div className="area-chips">
        {shown.length === 0 && <span className="muted small">{t("No match")}</span>}
        {shown.map(s => (
          <button key={s.standId} type="button" aria-expanded={open === s.standId}
            className={`stand-chip${s.cars.length ? "" : " idle"}${open === s.standId ? " on" : ""}`}
            title={s.title} onClick={() => setOpen(o => (o === s.standId ? null : s.standId))}>
            {shortStand(s.title)} <b>{s.cars.length}</b>
          </button>
        ))}
      </div>
      {current && <QueueList queue={current} />}
    </div>
  );
}

/** Each dispatcher's own show / hide of the strips (header checkboxes), remembered in this browser; on by default. */
const HIDE_KEY = { stands: "taxi.dispatch.hideStands", zones: "taxi.dispatch.hideZones" } as const;
type Kind = keyof typeof HIDE_KEY;
const hideListeners = new Set<() => void>();
const isHidden = (kind: Kind) => { try { return localStorage.getItem(HIDE_KEY[kind]) === "1"; } catch { return false; } };
function setHidden(kind: Kind, hide: boolean) {
  try { hide ? localStorage.setItem(HIDE_KEY[kind], "1") : localStorage.removeItem(HIDE_KEY[kind]); } catch { /* storage blocked */ }
  hideListeners.forEach(f => f());
}
function useShown(kind: Kind) {
  return useSyncExternalStore(f => { hideListeners.add(f); return () => { hideListeners.delete(f); }; }, () => !isHidden(kind));
}

/** Header checkboxes "Stands" / "Zones" (only for the strips the admin turned on). */
export function AreaStripToggles() {
  const setting = useCallCenterSetting();
  const stands = useShown("stands");
  const zones = useShown("zones");
  if (!setting.data || (!setting.data.showStands && !setting.data.showZones)) return null;
  return (
    <span className="strip-toggles">
      {setting.data.showStands && (
        <label className="check" title={t("Show or hide the stands strip")}>
          <input type="checkbox" checked={stands} onChange={e => setHidden("stands", !e.target.checked)} />{t("Stands")}
        </label>
      )}
      {setting.data.showZones && (
        <label className="check" title={t("Show or hide the zones strip")}>
          <input type="checkbox" checked={zones} onChange={e => setHidden("zones", !e.target.checked)} />{t("Zones")}
        </label>
      )}
    </span>
  );
}

/** The call center's stands + zones strips: on when the admin allows it (System settings) and the dispatcher's checkbox is ticked. */
export function AreaStrips() {
  const setting = useCallCenterSetting();
  const standsOn = useShown("stands");
  const zonesOn = useShown("zones");
  const showStands = (setting.data?.showStands ?? true) && standsOn;
  const showZones = (setting.data?.showZones ?? true) && zonesOn;
  if (!setting.data || (!showStands && !showZones)) return null;
  return (
    <div className="area-strips">
      {showStands && <AreaStrip kind="stands" />}
      {showZones && <AreaStrip kind="zones" />}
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

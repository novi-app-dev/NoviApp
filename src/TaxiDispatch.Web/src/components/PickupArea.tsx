import { useStandQueues, useZoneList } from "../api/hooks";

/** One drop-down's value: filled in from the pickup point until the dispatcher picks by hand. */
export interface AreaChoice { id: number | null; manual: boolean }

interface Props {
  located: boolean;                       // the pickup has a map point
  zone: AreaChoice;
  stand: AreaChoice;
  onZone: (id: number | null) => void;    // picked by hand
  onStand: (id: number | null) => void;
  onReset: () => void;                    // back to zone + stand worked out from the address
}

/**
 * Order form, under the pickup: Stand and Zone drop-downs side by side. Both are filled in from the pickup point
 * (the zone polygon / the stand's address polygon holding it); the dispatcher may pick others. Below: where the
 * values came from and who is first in line at the chosen stand.
 */
export function AreaFields({ located, zone, stand, onZone, onStand, onReset }: Props) {
  const zones = useZoneList();
  const queues = useStandQueues();
  const queue = stand.id != null ? queues.data?.find(s => s.standId === stand.id) : undefined;
  const first = queue?.cars[0];
  const manual = zone.manual || stand.manual;

  return (
    <div className="area-fields">
      <div className="row">
        <div className="field grow" data-field="stand">
          <label htmlFor="stand">Stand</label>
          <select id="stand" value={stand.id ?? ""} onChange={e => onStand(e.target.value ? Number(e.target.value) : null)}>
            <option value="">— no stand —</option>
            {queues.data?.map(s => (
              <option key={s.standId} value={s.standId}>{s.title} ({s.cars.length} waiting)</option>
            ))}
          </select>
        </div>
        <div className="field grow" data-field="zone">
          <label htmlFor="zone">Zone</label>
          <select id="zone" value={zone.id ?? ""} onChange={e => onZone(e.target.value ? Number(e.target.value) : null)}>
            <option value="">— no zone —</option>
            {zones.data?.map(z => <option key={z.id} value={z.id}>{z.title}</option>)}
          </select>
        </div>
      </div>
      <span className="small pickup-area" aria-live="polite">
        {manual
          ? <><span className="muted">{zone.manual && stand.manual ? "zone and stand" : zone.manual ? "zone" : "stand"} chosen by hand</span>{" "}
            <button type="button" className="link" onClick={onReset}>use the address</button></>
          : <span className="muted">{located ? "from the pickup address" : "enter the pickup to find its zone and stand"}</span>}
        {queue && (queue.cars.length === 0
          ? <span className="muted"> · no car waiting at the stand</span>
          : <> · {queue.cars.length} waiting, first <b>{first!.title}</b>
            {first!.driver && <span className="muted"> ({first!.driver.name}, {first!.waitingMin} min)</span>}</>)}
      </span>
    </div>
  );
}

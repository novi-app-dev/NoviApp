import { useStandQueues, useZoneList } from "../api/hooks";

import { t } from "../i18n";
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
          <label htmlFor="stand">{t("Stand")}</label>
          <select id="stand" value={stand.id ?? ""} onChange={e => onStand(e.target.value ? Number(e.target.value) : null)}>
            <option value="">{t("— no stand —")}</option>
            {queues.data?.map(s => (
              <option key={s.standId} value={s.standId}>{s.title} ({t("{n} waiting", { n: s.cars.length })})</option>
            ))}
          </select>
        </div>
        <div className="field grow" data-field="zone">
          <label htmlFor="zone">{t("Zone")}</label>
          <select id="zone" value={zone.id ?? ""} onChange={e => onZone(e.target.value ? Number(e.target.value) : null)}>
            <option value="">{t("— no zone —")}</option>
            {zones.data?.map(z => <option key={z.id} value={z.id}>{z.title}</option>)}
          </select>
        </div>
      </div>
      <span className="small pickup-area" aria-live="polite">
        {manual
          ? <><span className="muted">{zone.manual && stand.manual ? t("zone and stand chosen by hand") : zone.manual ? t("zone chosen by hand") : t("stand chosen by hand")}</span>{" "}
            <button type="button" className="link" onClick={onReset}>{t("use the address")}</button></>
          : <span className="muted">{located ? t("from the pickup address") : t("enter the pickup to find its zone and stand")}</span>}
        {queue && (queue.cars.length === 0
          ? <span className="muted">{" "}{t("· no car waiting at the stand")}</span>
          : <> · {t("{n} waiting, first", { n: queue.cars.length })} <b>{first!.title}</b>
            {first!.driver && <span className="muted"> ({first!.driver.name}, {t("{n} min", { n: first!.waitingMin })})</span>}</>)}
      </span>
    </div>
  );
}

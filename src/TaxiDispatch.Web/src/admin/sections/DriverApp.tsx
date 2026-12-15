import { useEffect, useState, type FormEvent } from "react";
import type { SectionProps } from "../Admin";
import { CheckField, FormActions } from "../fields";
import { can, useOne, useWrite } from "../useCrud";
import { AuditHistory } from "../../components/AuditHistory";
import { t } from "../../i18n";
import { CannedList, OfferForm, ShiftForm } from "./Settings";

/** Driver app settings (user's request): what the driver application shows and how it behaves. */
export function DriverApp(_: SectionProps) {
  return (
    <div className="detail settings-page">
      <ListsForm />
      <OfferForm />
      <ShiftForm />
      <CannedList audience="driver" title={t("Predefined messages – driver")}
        help={t("Quick replies the driver app offers the driver (e.g. \"On my way\", \"Customer not here\"). One message per line, in the order they are shown.")} />
      {can("supervisor") && <AuditHistory entity="settings" />}
    </div>
  );
}

interface DriverAppSetting { showStands: boolean; showZones: boolean; zoneFreeCars: boolean; zoneBusyCars: boolean; heatMap: boolean }

/** Stands / zones lists in the driver app (user's choice: two switches, both on by default). */
function ListsForm() {
  const current = useOne<DriverAppSetting>("/api/settings/driver-app");
  const write = useWrite();
  const canWrite = can("admin");
  const [value, setValue] = useState<DriverAppSetting>({ showStands: true, showZones: true, zoneFreeCars: true, zoneBusyCars: false, heatMap: false });
  useEffect(() => { if (current.data) setValue(current.data); }, [current.data]);

  function submit(e: FormEvent) {
    e.preventDefault();
    write.run("/api/settings/driver-app", "PUT", value, t("Driver app settings saved")).catch(() => {});
  }

  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{t("Stand and zone lists")}</h2></div>
      <p className="muted">{t("Drivers can see how many cars wait on each stand and in each zone, and who is in line. Turned off, the list disappears from the driver app (🅿 button and menu) within a minute.")}</p>
      <div style={{ display: "flex", flexDirection: "column" }}>
      <CheckField label={t("Show the stands list")} checked={value.showStands}
        onChange={v => setValue({ ...value, showStands: v })} disabled={!canWrite} />
      <CheckField label={t("Show the zones list")} checked={value.showZones}
        onChange={v => setValue({ ...value, showZones: v })} disabled={!canWrite} />
        <div style={{ display: "flex", flexDirection: "column", paddingLeft: 24 }}>
          <CheckField label={t("Zones list: free cars (in line)")} checked={value.zoneFreeCars}
            onChange={v => setValue({ ...value, zoneFreeCars: v })} disabled={!canWrite || !value.showZones} />
          <CheckField label={t("Zones list: busy cars (to the customer, customer in the car)")} checked={value.zoneBusyCars}
            onChange={v => setValue({ ...value, zoneBusyCars: v })} disabled={!canWrite || !value.showZones} />
        </div>
      </div>
      <h3>{t("Heat map of busy areas")}</h3>
      <p className="muted">{t("Drivers see where orders are expected now (the same weekday and hour over the last 8 weeks, plus orders waiting for a car), compared with the free cars there. Turned on, drivers show or hide it with the 🔥 button on the map.")}</p>
      <CheckField label={t("Show the heat map in the driver app")} checked={value.heatMap}
        onChange={v => setValue({ ...value, heatMap: v })} disabled={!canWrite} />
      <FormActions canWrite={canWrite} busy={write.busy} isNew={false} />
    </form>
  );
}

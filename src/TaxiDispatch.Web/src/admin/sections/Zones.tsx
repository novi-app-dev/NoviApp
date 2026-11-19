import { useState, type FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { ListPane } from "../ListPane";
import { confirmDelete, FormActions, NumberField, SelectField, TextField } from "../fields";
import { can, useForm, useList, useOne, useWrite } from "../useCrud";
import { AreasOverview, PolygonEditor, type Pt } from "../PolygonEditor";
import type { AdminZone, ZoneRequest } from "../types";

import { t } from "../../i18n";
const ZONE_COLOR = "#2563eb";
const ALL = "/api/zones";

/** Dispatch zones: list, add, edit, delete; the area is drawn on the map. */
export function Zones({ sel, go }: SectionProps) {
  const one = useOne<AdminZone>(typeof sel === "number" ? `${ALL}/${sel}` : null);
  const all = useList<AdminZone>(["zones"], ALL);
  const zones = all.data?.items ?? [];
  const canWrite = can("supervisor");
  return (
    <Split missing={one.error} hint={t("Select a zone, or add a new one.")}
      list={<ListPane<AdminZone> name="zones" url={() => ALL} localSearch={(z, s) => z.title.toLowerCase().includes(s)}
        row={z => ({ title: z.title, sub: `${t("Order {n}", { n: z.orderValue })} · ${t("{n} corners", { n: z.polygon.length })}` })}
        getId={z => z.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t(t("New zone"))} />}>
      {sel === null && zones.length > 0 && (
        <div>
          <div className="record-head"><h2>{t("All zones")}</h2><span className="muted small">{t("{n} zones · click one to open it", { n: zones.length })}</span></div>
          <AreasOverview areas={zones.map(z => ({ id: z.id, title: z.title, points: z.polygon }))} color={ZONE_COLOR} onSelect={go} />
        </div>
      )}
      {sel === "new" && <ZoneForm key="new" zone={null} zones={zones} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
      {typeof sel === "number" && one.data &&
        <ZoneForm key={one.data.id} zone={one.data} zones={zones} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
    </Split>
  );
}

function ZoneForm({ zone: z, zones, canWrite, onSaved, onDeleted }: {
  zone: AdminZone | null; zones: AdminZone[]; canWrite: boolean; onSaved: (id: number) => void; onDeleted: () => void;
}) {
  const write = useWrite();
  const { values: v, set } = useForm({
    title: z?.title ?? "",
    orderValue: z?.orderValue ?? (Math.max(0, ...zones.map(x => x.orderValue)) + 1) as number | null,
    autodispatchDistanceLimit: z?.autodispatchDistanceLimit ?? null as number | null,
    driverPickupMaximumMinutes: z?.driverPickupMaximumMinutes ?? null as number | null,
  });
  const [backups, setBackups] = useState<(number | null)[]>(
    z ? [z.backupZone1Id, z.backupZone2Id, z.backupZone3Id, z.backupZone4Id, z.backupZone5Id] : [null, null, null, null, null]);
  const [polygon, setPolygon] = useState<Pt[]>(z?.polygon ?? []);
  const others = zones.filter(x => x.id !== z?.id);

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (polygon.length < 3) return; // the warning under the map says what is missing
    const body: ZoneRequest = {
      title: v.title.trim(), orderValue: v.orderValue ?? 0,
      autodispatchDistanceLimit: v.autodispatchDistanceLimit, driverPickupMaximumMinutes: v.driverPickupMaximumMinutes,
      backupZoneIds: backups.filter((b): b is number => b != null), polygon,
    };
    try {
      if (z) await write.run(`${ALL}/${z.id}`, "PUT", body, t("Zone saved"));
      else onSaved((await write.run<AdminZone>(ALL, "POST", body, t("Zone created"))).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{z ? z.title : t("New zone")}</h2></div>
      <div className="form-grid">
        <TextField label={t("Title")} value={v.title} onChange={set("title")} required maxLength={100} disabled={ro} />
        <NumberField label={t("Order")} value={v.orderValue} onChange={set("orderValue")} min={0} required disabled={ro} hint={t("Position in lists")} />
        <NumberField label={t("Auto dispatch distance limit (m)")} value={v.autodispatchDistanceLimit} onChange={set("autodispatchDistanceLimit")}
          min={0} step={50} disabled={ro} hint={t("Empty = no limit")} />
        <NumberField label={t("Driver pickup maximum (min)")} value={v.driverPickupMaximumMinutes} onChange={set("driverPickupMaximumMinutes")}
          min={0} disabled={ro} hint={t("Empty = no limit")} />
      </div>
      <h3 className="sub-head">{t("Backup zones")}{" "}<span className="muted small">{t("— searched in this order when the zone has no free car")}</span></h3>
      <div className="form-grid">
        {backups.map((b, i) => (
          <SelectField<number> key={i} label={t("Backup {n}", { n: i + 1 })} value={b} empty="—" disabled={ro}
            options={others.filter(o => o.id === b || !backups.includes(o.id)).map(o => [o.id, o.title])}
            onChange={id => setBackups(list => list.map((x, j) => (j === i ? id : x)))} />
        ))}
      </div>
      <h3 className="sub-head">{t("Area")}</h3>
      <PolygonEditor readOnly={ro} active="zone" onActive={() => {}}
        layers={[{ key: "zone", label: t("Zone"), color: ZONE_COLOR, points: polygon }]}
        onChange={(_, pts) => setPolygon(pts)}
        context={others.map(o => ({ id: o.id, title: o.title, points: o.polygon }))} />
      {polygon.length < 3 && canWrite && <p className="warn small">{t("Draw the zone on the map (at least 3 corners) before saving.")}</p>}
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!z}
        onDelete={z ? () => confirmDelete(t("zone {name}", { name: z.title }))
          && write.run(`${ALL}/${z.id}`, "DELETE", undefined, t("Zone deleted")).then(onDeleted, () => {}) : undefined} />
    </form>
  );
}

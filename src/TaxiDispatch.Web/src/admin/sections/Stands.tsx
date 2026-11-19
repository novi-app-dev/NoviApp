import { useState, type FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { ListPane } from "../ListPane";
import { confirmDelete, FormActions, NumberField, SelectField, TextField } from "../fields";
import { can, useForm, useList, useOne, useWrite } from "../useCrud";
import { AreasOverview, PolygonEditor, type Pt } from "../PolygonEditor";
import type { AdminStand, StandRequest } from "../types";

import { t } from "../../i18n";
const LOCATION_COLOR = "#d93a3a";
const ADDRESS_COLOR = "#2563eb";
const ALL = "/api/stands";

/**
 * Taxi stands: two polygons each. Stand location = where a car waiting inside is registered to the stand;
 * addresses = the area whose pickups belong to the stand.
 */
export function Stands({ sel, go }: SectionProps) {
  const one = useOne<AdminStand>(typeof sel === "number" ? `${ALL}/${sel}` : null);
  const all = useList<AdminStand>(["stands"], ALL);
  const stands = all.data?.items ?? [];
  const canWrite = can("supervisor");
  return (
    <Split missing={one.error} hint={t("Select a stand, or add a new one.")}
      list={<ListPane<AdminStand> name="stands" url={() => ALL} localSearch={(s, tItem) => s.title.toLowerCase().includes(tItem)}
        row={s => ({ title: s.title, sub: `${t("Order {n}", { n: s.orderValue })}${s.backupStandId ? ` · ${t("backup {stand}", { stand: stands.find(x => x.id === s.backupStandId)?.title ?? "?" })}` : ""}` })}
        getId={s => s.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t(t("New stand"))} />}>
      {sel === null && stands.length > 0 && (
        <div>
          <div className="record-head"><h2>{t("All stands")}</h2><span className="muted small">{t("{n} stands (address areas) · click one to open it", { n: stands.length })}</span></div>
          <AreasOverview areas={stands.map(s => ({ id: s.id, title: s.title, points: s.addressPolygon }))} color={ADDRESS_COLOR} onSelect={go} />
        </div>
      )}
      {sel === "new" && <StandForm key="new" stand={null} stands={stands} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
      {typeof sel === "number" && one.data &&
        <StandForm key={one.data.id} stand={one.data} stands={stands} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
    </Split>
  );
}

type Layer = "location" | "address";

function StandForm({ stand: s, stands, canWrite, onSaved, onDeleted }: {
  stand: AdminStand | null; stands: AdminStand[]; canWrite: boolean; onSaved: (id: number) => void; onDeleted: () => void;
}) {
  const write = useWrite();
  const { values: v, set } = useForm({
    title: s?.title ?? "",
    orderValue: s?.orderValue ?? 0 as number | null,
    backupStandId: s?.backupStandId ?? null as number | null,
  });
  const [poly, setPoly] = useState<Record<Layer, Pt[]>>({ location: s?.locationPolygon ?? [], address: s?.addressPolygon ?? [] });
  const [active, setActive] = useState<Layer>("location");
  const others = stands.filter(x => x.id !== s?.id);
  const ready = poly.location.length >= 3 && poly.address.length >= 3;

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (!ready) return; // the warning under the map says what is missing
    const body: StandRequest = {
      title: v.title.trim(), orderValue: v.orderValue ?? 0, backupStandId: v.backupStandId,
      locationPolygon: poly.location, addressPolygon: poly.address,
    };
    try {
      if (s) await write.run(`${ALL}/${s.id}`, "PUT", body, t("Stand saved"));
      else onSaved((await write.run<AdminStand>(ALL, "POST", body, t("Stand created"))).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{s ? s.title : t("New stand")}</h2></div>
      <div className="form-grid">
        <TextField label={t("Title")} value={v.title} onChange={set("title")} required maxLength={100} disabled={ro} />
        <NumberField label={t("Order")} value={v.orderValue} onChange={set("orderValue")} min={0} disabled={ro} hint={t("Position in lists")} />
        <SelectField<number> label={t("Backup stand")} value={v.backupStandId} onChange={set("backupStandId")} empty="—" disabled={ro}
          options={others.map(o => [o.id, o.title])} hint={t("Used when this stand has no car")} />
      </div>
      <h3 className="sub-head">{t("Areas")}</h3>
      <p className="muted small legend">
        <i style={{ background: LOCATION_COLOR }} /> <b>{t("Stand location")}</b>{" "}{t("— a car inside it is registered to the stand.")}{" "}
        <i style={{ background: ADDRESS_COLOR }} /> <b>{t("Addresses")}</b>{" "}{t("— pickups inside it belong to the stand.")}
      </p>
      <PolygonEditor readOnly={ro} active={active} onActive={k => setActive(k as Layer)}
        layers={[
          { key: "location", label: t("Stand location"), color: LOCATION_COLOR, points: poly.location },
          { key: "address", label: t("Addresses"), color: ADDRESS_COLOR, points: poly.address },
        ]}
        onChange={(k, pts) => setPoly(p => ({ ...p, [k]: pts }))}
        context={others.map(o => ({ id: o.id, title: o.title, points: o.addressPolygon }))}
        tools={active === "address" && poly.location.length >= 3 && (
          <button type="button" onClick={() => setPoly(p => ({ ...p, address: p.location.map(x => [...x] as Pt) }))}>
            {t("Copy stand location")}
          </button>
        )} />
      {!ready && canWrite && <p className="warn small">{t("Draw both areas (at least 3 corners each) before saving.")}</p>}
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!s}
        onDelete={s ? () => confirmDelete(t("stand {name}", { name: s.title }))
          && write.run(`${ALL}/${s.id}`, "DELETE", undefined, t("Stand deleted")).then(onDeleted, () => {}) : undefined} />
    </form>
  );
}

import { useState, type FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { DocumentsTable } from "../DocumentsTable";
import { AuditHistory } from "../../components/AuditHistory";
import { CategoryChecks } from "../CategoryChecks";
import { CheckField, EntityPicker, FormActions, NumberField, TextAreaField, TextField, type Picked } from "../fields";
import { can, orNull, useForm, useOne, useWrite } from "../useCrud";
import { companyPicker } from "./pickers";
import type { AdminVehicle, VehicleRequest } from "../types";
import { q } from "../../api/client";

import { t, locale } from "../../i18n";
const DOC_TYPES: [string, string][] = [
  ["Registration", t("Registration")], ["Insurance", t("Insurance")], ["TechnicalInspection", t("Technical inspection")], ["TaxiLicence", t("Taxi licence")],
];

export function Vehicles({ sel, go }: SectionProps) {
  const one = useOne<AdminVehicle>(typeof sel === "number" ? `/api/vehicles/${sel}` : null);
  const canWrite = can("supervisor");
  return (
    <Split missing={one.error} hint={t("Select a vehicle, or add a new one.")}
      list={<ListPane<AdminVehicle> name="vehicles" searchPlaceholder={t("Registration, make, model or number")}
        url={(search, inactive, pageSize) => `/api/vehicles?${q({ search, includeInactive: inactive, pageSize })}`}
        filterLabel={t("Show inactive vehicles")}
        row={v => ({
          title: <>{v.registration}{v.vehicleNumber && <span className="muted">{" · "}{t("car {number}", { number: v.vehicleNumber })}</span>}</>,
          sub: `${v.make} ${v.model}${v.color ? `, ${v.color}` : ""} · ${t("{n} seats", { n: v.seats })}${v.company ? ` · ${v.company}` : ""}`,
          badge: !v.active ? <Badge kind="muted">{t("inactive")}</Badge> : v.blocked ? <Badge kind="danger">{t("blocked")}</Badge> : null,
          dim: !v.active,
        })}
        getId={v => v.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t(t("New vehicle"))} />}>
      {sel === "new" && <VehicleForm key="new" vehicle={null} canWrite={canWrite} onSaved={go} />}
      {typeof sel === "number" && one.data && (
        <>
          <VehicleForm key={one.data.id} vehicle={one.data} canWrite={canWrite} onSaved={go} />
          <CategoryChecks url={`/api/vehicles/${sel}/categories`} typeId={2} title={t("Vehicle categories")} canWrite={canWrite} />
          <DocumentsTable baseUrl={`/api/vehicles/${sel}/documents`} types={DOC_TYPES} canWrite={canWrite} />
          {canWrite && <AuditHistory entity="vehicles" id={sel} />}
        </>
      )}
    </Split>
  );
}

function VehicleForm({ vehicle: x, canWrite, onSaved }: { vehicle: AdminVehicle | null; canWrite: boolean; onSaved: (id: number) => void }) {
  const write = useWrite();
  const { values: v, set } = useForm({
    registration: x?.registration ?? "", vehicleNumber: x?.vehicleNumber ?? "", make: x?.make ?? "", model: x?.model ?? "",
    color: x?.color ?? "", year: x?.year ?? null, seats: x?.seats ?? 4 as number | null, vin: x?.vin ?? "", blocked: x?.blocked ?? false,
    note: x?.note ?? "",
  });
  const [company, setCompany] = useState<Picked | null>(x?.companyId ? { id: x.companyId, name: x.company ?? `#${x.companyId}` } : null);

  async function submit(e: FormEvent) {
    e.preventDefault();
    const body: VehicleRequest = {
      registration: v.registration.trim(), vehicleNumber: orNull(v.vehicleNumber), make: v.make.trim(), model: v.model.trim(),
      color: orNull(v.color), year: v.year, seats: v.seats ?? 4, vin: orNull(v.vin), companyId: company?.id ?? null,
      blocked: v.blocked, note: orNull(v.note),
    };
    try {
      if (x) await write.run(`/api/vehicles/${x.id}`, "PUT", body, t("Vehicle saved"));
      else onSaved((await write.run<AdminVehicle>("/api/vehicles", "POST", body, t("Vehicle created"))).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head">
        <h2>{x ? x.registration : t("New vehicle")}</h2>
        {x && !x.active && <Badge kind="muted">{t("inactive since {date}", { date: new Date(x.deactivatedAt!).toLocaleDateString(locale()) })}</Badge>}
      </div>
      <div className="form-grid">
        <TextField label={t("Registration")} value={v.registration} onChange={set("registration")} required maxLength={30} disabled={ro}
          hint={t("Stored without spaces / dashes")} />
        <TextField label={t("Car number")} value={v.vehicleNumber} onChange={set("vehicleNumber")} maxLength={20} disabled={ro}
          hint={t("As in the fleet system (links the car on the map)")} />
        <TextField label={t("Make")} value={v.make} onChange={set("make")} required maxLength={50} disabled={ro} />
        <TextField label={t("Model")} value={v.model} onChange={set("model")} required maxLength={50} disabled={ro} />
        <TextField label={t("Color")} value={v.color} onChange={set("color")} maxLength={30} disabled={ro} />
        <NumberField label={t("Year")} value={v.year} onChange={set("year")} min={1950} max={2100} disabled={ro} />
        <NumberField label={t("Seats")} value={v.seats} onChange={set("seats")} min={1} max={20} required disabled={ro} />
        <TextField label="VIN" value={v.vin} onChange={set("vin")} maxLength={17} disabled={ro} />
        <EntityPicker label={t("Company")} value={company} onChange={setCompany} disabled={ro} {...companyPicker} />
        <TextAreaField label={t("Note")} value={v.note} onChange={set("note")} disabled={ro} />
        <CheckField label={t("Blocked (can't get rides)")} checked={v.blocked} onChange={set("blocked")} disabled={ro} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!x}>
        {x && (x.active
          ? <button type="button" disabled={write.busy}
              onClick={() => window.confirm(t("Deactivate {vehicle}? Drivers who have it as default vehicle lose it.", { vehicle: x.registration }))
                && write.run(`/api/vehicles/${x.id}/deactivate`, "POST", undefined, t("Vehicle deactivated")).catch(() => {})}>{t("Deactivate")}</button>
          : <button type="button" disabled={write.busy}
              onClick={() => write.run(`/api/vehicles/${x.id}/activate`, "POST", undefined, t("Vehicle activated")).catch(() => {})}>{t("Activate")}</button>)}
      </FormActions>
    </form>
  );
}

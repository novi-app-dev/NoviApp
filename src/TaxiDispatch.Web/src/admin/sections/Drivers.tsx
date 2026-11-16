import { useState, type FormEvent } from "react";
import type { SectionProps } from "../Admin";
import { Split } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { DocumentsTable } from "../DocumentsTable";
import { CategoryChecks } from "../CategoryChecks";
import { CheckField, DateField, EntityPicker, FormActions, NumberField, TextAreaField, TextField, type Picked } from "../fields";
import { can, orNull, useForm, useOne, useWrite } from "../useCrud";
import { companyPicker, vehiclePicker } from "./pickers";
import type { AdminDriver, DriverRequest, PaymentInfo } from "../types";
import { q } from "../../api/client";
import { ApiError } from "../../api/client";

const DOC_TYPES: [string, string][] = [["DrivingLicence", "Driving licence"], ["TaxiPermit", "Taxi permit"]];

export function Drivers({ sel, go }: SectionProps) {
  const one = useOne<AdminDriver>(typeof sel === "number" ? `/api/drivers/${sel}` : null);
  const canWrite = can("supervisor");
  return (
    <Split missing={one.error} hint="Select a driver, or add a new one."
      list={<ListPane<AdminDriver> name="drivers" searchPlaceholder="Name, phone or number"
        url={(search, inactive, pageSize) => `/api/drivers?${q({ search, includeInactive: inactive, pageSize })}`}
        filterLabel="Show inactive drivers"
        row={d => ({
          title: `${d.surname} ${d.name}`,
          sub: [d.driverNumber && `#${d.driverNumber}`, d.phone, d.defaultVehicle].filter(Boolean).join(" · "),
          badge: !d.active ? <Badge kind="muted">inactive</Badge> : d.blocked ? <Badge kind="danger">blocked</Badge> : null,
          dim: !d.active,
        })}
        getId={d => d.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel="New driver" />}>
      {sel === "new" && <DriverForm key="new" driver={null} canWrite={canWrite} onSaved={go} />}
      {typeof sel === "number" && one.data && (
        <>
          <DriverForm key={one.data.id} driver={one.data} canWrite={canWrite} onSaved={go} />
          <CategoryChecks url={`/api/drivers/${sel}/categories`} typeId={1} title="Driver categories" canWrite={canWrite} />
          <DocumentsTable baseUrl={`/api/drivers/${sel}/documents`} types={DOC_TYPES} licenceCategories canWrite={canWrite} />
          {can("supervisor") && <PaymentInfoForm driverId={sel} />}
        </>
      )}
    </Split>
  );
}

function DriverForm({ driver: d, canWrite, onSaved }: { driver: AdminDriver | null; canWrite: boolean; onSaved: (id: number) => void }) {
  const write = useWrite();
  const { values: v, set } = useForm({
    name: d?.name ?? "", surname: d?.surname ?? "", driverNumber: d?.driverNumber ?? "", phone: d?.phone ?? "",
    email: d?.email ?? "", password: "", blocked: d?.blocked ?? false, address: d?.address ?? "", birthdate: d?.birthdate ?? null,
    note: d?.note ?? "", commissionPercent: d?.commissionPercent ?? null as number | null,
  });
  const [company, setCompany] = useState<Picked | null>(d?.companyId ? { id: d.companyId, name: d.company ?? `#${d.companyId}` } : null);
  const [vehicle, setVehicle] = useState<Picked | null>(d?.defaultVehicleId ? { id: d.defaultVehicleId, name: d.defaultVehicle ?? `#${d.defaultVehicleId}` } : null);

  async function submit(e: FormEvent) {
    e.preventDefault();
    const body: DriverRequest = {
      name: v.name.trim(), surname: v.surname.trim(), driverNumber: orNull(v.driverNumber), phone: v.phone.trim(),
      email: orNull(v.email), password: orNull(v.password), blocked: v.blocked, companyId: company?.id ?? null,
      defaultVehicleId: vehicle?.id ?? null, note: orNull(v.note), address: orNull(v.address), birthdate: v.birthdate,
      commissionPercent: v.commissionPercent,
    };
    try {
      if (d) { await write.run(`/api/drivers/${d.id}`, "PUT", body, "Driver saved"); set("password")(""); }
      else onSaved((await write.run<AdminDriver>("/api/drivers", "POST", body, "Driver created")).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head">
        <h2>{d ? `${d.name} ${d.surname}` : "New driver"}</h2>
        {d && !d.active && <Badge kind="muted">inactive since {new Date(d.deactivatedAt!).toLocaleDateString("sl-SI")}</Badge>}
      </div>
      <div className="form-grid">
        <TextField label="Name" value={v.name} onChange={set("name")} required maxLength={100} disabled={ro} />
        <TextField label="Surname" value={v.surname} onChange={set("surname")} required maxLength={100} disabled={ro} />
        <TextField label="Driver number" value={v.driverNumber} onChange={set("driverNumber")} maxLength={20} disabled={ro} />
        <TextField label="Phone" value={v.phone} onChange={set("phone")} required maxLength={30} disabled={ro} type="tel" />
        <TextField label="E-mail" value={v.email} onChange={set("email")} maxLength={200} disabled={ro} type="email" />
        <TextField label={d?.hasPassword ? "New app password" : "App password"} value={v.password} onChange={set("password")}
          type="password" autoComplete="new-password" disabled={ro}
          hint={d?.hasPassword ? "Has a password · leave empty to keep it" : "At least 8 characters; empty = no app login"} />
        <EntityPicker label="Company" value={company} onChange={setCompany} disabled={ro} {...companyPicker} />
        <EntityPicker label="Default vehicle" value={vehicle} onChange={setVehicle} disabled={ro} {...vehiclePicker} />
        <TextField label="Address" value={v.address} onChange={set("address")} maxLength={300} disabled={ro} />
        <DateField label="Birthdate" value={v.birthdate} onChange={set("birthdate")} disabled={ro} />
        <NumberField label="Commission %" value={v.commissionPercent} onChange={set("commissionPercent")} min={0} max={100} step={0.5}
          disabled={ro} hint="Company share of this driver's rides · empty = default (Admin → Commission)" />
        <TextAreaField label="Note" value={v.note} onChange={set("note")} disabled={ro} />
        <CheckField label="Blocked (can't get rides)" checked={v.blocked} onChange={set("blocked")} disabled={ro} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!d}>
        {d && (d.active
          ? <button type="button" disabled={write.busy}
              onClick={() => window.confirm(`Deactivate ${d.name} ${d.surname}? They stay in the history and can be activated again.`)
                && write.run(`/api/drivers/${d.id}/deactivate`, "POST", undefined, "Driver deactivated").catch(() => {})}>Deactivate</button>
          : <button type="button" disabled={write.busy}
              onClick={() => write.run(`/api/drivers/${d.id}/activate`, "POST", undefined, "Driver activated").catch(() => {})}>Activate</button>)}
      </FormActions>
    </form>
  );
}

/** Bank details for paying the driver (Supervisor only). */
function PaymentInfoForm({ driverId }: { driverId: number }) {
  const url = `/api/drivers/${driverId}/payment-info`;
  const info = useOne<PaymentInfo>(url);
  const missing = info.error instanceof ApiError && info.error.status === 404;
  if (info.isLoading) return null;
  if (info.error && !missing) return <p className="error small">{info.error.message}</p>;
  return <PaymentInfoFields key={info.data ? "has" : "none"} url={url} info={missing ? null : info.data ?? null} />;
}

function PaymentInfoFields({ url, info }: { url: string; info: PaymentInfo | null }) {
  const write = useWrite();
  const { values: v, set } = useForm({
    accountHolder: info?.accountHolder ?? "", iban: info?.iban ?? "", bic: info?.bic ?? "", bankName: info?.bankName ?? "",
    taxNumber: info?.taxNumber ?? "", vatPayer: info?.vatPayer ?? false,
  });
  function submit(e: FormEvent) {
    e.preventDefault();
    write.run(url, "PUT", {
      accountHolder: v.accountHolder.trim(), iban: v.iban.trim(), bic: orNull(v.bic), bankName: orNull(v.bankName),
      taxNumber: orNull(v.taxNumber), vatPayer: v.vatPayer,
    }, "Payment info saved").catch(() => {});
  }
  return (
    <form className="sub" onSubmit={submit}>
      <div className="sub-head"><h3>Payment info</h3></div>
      <div className="form-grid">
        <TextField label="Account holder" value={v.accountHolder} onChange={set("accountHolder")} required maxLength={200} />
        <TextField label="IBAN" value={v.iban} onChange={set("iban")} required placeholder="SI56 …" />
        <TextField label="BIC" value={v.bic} onChange={set("bic")} />
        <TextField label="Bank" value={v.bankName} onChange={set("bankName")} maxLength={100} />
        <TextField label="Tax number" value={v.taxNumber} onChange={set("taxNumber")} maxLength={20} />
        <CheckField label="VAT payer" checked={v.vatPayer} onChange={set("vatPayer")} />
      </div>
      <div className="actions wrap">
        <button className="primary" disabled={write.busy}>Save payment info</button>
        {info && <button type="button" className="danger" disabled={write.busy}
          onClick={() => window.confirm("Delete the payment info?") && write.run(url, "DELETE", undefined, "Payment info deleted").catch(() => {})}>Delete</button>}
      </div>
    </form>
  );
}

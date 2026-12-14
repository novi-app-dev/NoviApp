import { useState, type FormEvent } from "react";
import type { SectionProps } from "../Admin";
import { Split } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { DocumentsTable } from "../DocumentsTable";
import { CategoryChecks } from "../CategoryChecks";
import { DriverPhoto } from "../DriverPhoto";
import { DriverRatings } from "../DriverRatings";
import { AuditHistory } from "../../components/AuditHistory";
import { CheckField, DateField, EntityPicker, FormActions, NumberField, TextAreaField, TextField, type Picked } from "../fields";
import { can, orNull, useForm, useOne, useWrite } from "../useCrud";
import { companyPicker, vehiclePicker } from "./pickers";
import type { AdminDriver, DriverRequest, PaymentInfo } from "../types";
import { q } from "../../api/client";
import { ApiError } from "../../api/client";

import { t, locale } from "../../i18n";
const DOC_TYPES: [string, string][] = [["DrivingLicence", t("Driving licence")], ["TaxiPermit", t("Taxi permit")]];

export function Drivers({ sel, go }: SectionProps) {
  const one = useOne<AdminDriver>(typeof sel === "number" ? `/api/drivers/${sel}` : null);
  const canWrite = can("supervisor");
  return (
    <Split missing={one.error} hint={t("Select a driver, or add a new one.")}
      list={<ListPane<AdminDriver> name="drivers" searchPlaceholder={t("Name, phone or number")}
        url={(search, inactive, pageSize) => `/api/drivers?${q({ search, includeInactive: inactive, pageSize })}`}
        filterLabel={t("Show inactive drivers")}
        row={d => ({
          title: `${d.surname} ${d.name}`,
          sub: [d.driverNumber && `#${d.driverNumber}`, d.phone, d.defaultVehicle].filter(Boolean).join(" · "),
          badge: !d.active ? <Badge kind="muted">{t("inactive")}</Badge> : d.blocked ? <Badge kind="danger">{t("blocked")}</Badge> : null,
          dim: !d.active,
        })}
        getId={d => d.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t("New driver")} />}>
      {sel === "new" && <DriverForm key="new" driver={null} canWrite={canWrite} onSaved={go} />}
      {typeof sel === "number" && one.data && (
        <>
          <DriverForm key={one.data.id} driver={one.data} canWrite={canWrite} onSaved={go} />
          <DriverPhoto driverId={one.data.id} hasPhoto={one.data.hasPhoto} canWrite={canWrite} />
          <CategoryChecks url={`/api/drivers/${sel}/categories`} typeId={1} title={t("Driver categories")} canWrite={canWrite} />
          <DocumentsTable baseUrl={`/api/drivers/${sel}/documents`} types={DOC_TYPES} licenceCategories canWrite={canWrite} />
          {can("supervisor") && <DriverRatings driverId={sel} />}
          {can("supervisor") && <PaymentInfoForm driverId={sel} />}
          {can("supervisor") && <AuditHistory entity="drivers" id={sel} />}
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
    monthlyPayment: d?.monthlyPayment ?? false, monthlyFee: d?.monthlyFee ?? null as number | null,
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
      monthlyPayment: v.monthlyPayment, monthlyFee: v.monthlyPayment ? v.monthlyFee : null,
    };
    try {
      if (d) { await write.run(`/api/drivers/${d.id}`, "PUT", body, t("Driver saved")); set("password")(""); }
      else onSaved((await write.run<AdminDriver>("/api/drivers", "POST", body, t("Driver created"))).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head">
        <h2>{d ? `${d.name} ${d.surname}` : t("New driver")}</h2>
        {d && !d.active && <Badge kind="muted">{t("inactive since {date}", { date: new Date(d.deactivatedAt!).toLocaleDateString(locale()) })}</Badge>}
      </div>
      <div className="form-grid">
        <TextField label={t("Name")} value={v.name} onChange={set("name")} required maxLength={100} disabled={ro} />
        <TextField label={t("Surname")} value={v.surname} onChange={set("surname")} required maxLength={100} disabled={ro} />
        <TextField label={t("Driver number")} value={v.driverNumber} onChange={set("driverNumber")} maxLength={20} disabled={ro} />
        <TextField label={t("Phone")} value={v.phone} onChange={set("phone")} required maxLength={30} disabled={ro} type="tel" />
        <TextField label={t("E-mail")} value={v.email} onChange={set("email")} maxLength={200} disabled={ro} type="email" />
        <TextField label={d?.hasPassword ? t("New app password") : t("App password")} value={v.password} onChange={set("password")}
          type="password" autoComplete="new-password" disabled={ro}
          hint={d?.hasPassword ? t("Has a password · leave empty to keep it") : t("At least 8 characters; empty = no app login")} />
        <EntityPicker label={t("Company")} value={company} onChange={setCompany} disabled={ro} {...companyPicker} />
        <EntityPicker label={t("Default vehicle")} value={vehicle} onChange={setVehicle} disabled={ro} {...vehiclePicker} />
        <TextField label={t("Address")} value={v.address} onChange={set("address")} maxLength={300} disabled={ro} />
        <DateField label={t("Birthdate")} value={v.birthdate} onChange={set("birthdate")} disabled={ro} />
        <CheckField label={t("Fixed monthly payment")} checked={v.monthlyPayment} onChange={set("monthlyPayment")} disabled={ro} />
        {v.monthlyPayment
          ? <NumberField label={t("Monthly amount €")} value={v.monthlyFee} onChange={set("monthlyFee")} min={0} step={1}
              disabled={ro} hint={t("No commission per ride for this driver")} />
          : <NumberField label={t("Commission %")} value={v.commissionPercent} onChange={set("commissionPercent")} min={0} max={100} step={0.5}
              disabled={ro} hint={t("Company share of this driver's rides · empty = default (Admin → Commission)")} />}
        <TextAreaField label={t("Note")} value={v.note} onChange={set("note")} disabled={ro} />
        <CheckField label={t("Blocked (can't get rides)")} checked={v.blocked} onChange={set("blocked")} disabled={ro} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!d}>
        {d && (d.active
          ? <button type="button" disabled={write.busy}
              onClick={() => window.confirm(t("Deactivate {name}? They stay in the history and can be activated again.", { name: `${d.name} ${d.surname}` }))
                && write.run(`/api/drivers/${d.id}/deactivate`, "POST", undefined, t("Driver deactivated")).catch(() => {})}>{t("Deactivate")}</button>
          : <button type="button" disabled={write.busy}
              onClick={() => write.run(`/api/drivers/${d.id}/activate`, "POST", undefined, t("Driver activated")).catch(() => {})}>{t("Activate")}</button>)}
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
    }, t("Payment info saved")).catch(() => {});
  }
  return (
    <form className="sub" onSubmit={submit}>
      <div className="sub-head"><h3>{t("Payment info")}</h3></div>
      <div className="form-grid">
        <TextField label={t("Account holder")} value={v.accountHolder} onChange={set("accountHolder")} required maxLength={200} />
        <TextField label="IBAN" value={v.iban} onChange={set("iban")} required placeholder={t("SI56 …")} />
        <TextField label="BIC" value={v.bic} onChange={set("bic")} />
        <TextField label={t("Bank")} value={v.bankName} onChange={set("bankName")} maxLength={100} />
        <TextField label={t("Tax number")} value={v.taxNumber} onChange={set("taxNumber")} maxLength={20} />
        <CheckField label={t("VAT payer")} checked={v.vatPayer} onChange={set("vatPayer")} />
      </div>
      <div className="actions wrap">
        <button className="primary" disabled={write.busy}>{t("Save payment info")}</button>
        {info && <button type="button" className="danger" disabled={write.busy}
          onClick={() => window.confirm(t("Delete the payment info?")) && write.run(url, "DELETE", undefined, t("Payment info deleted")).catch(() => {})}>{t("Delete")}</button>}
      </div>
    </form>
  );
}

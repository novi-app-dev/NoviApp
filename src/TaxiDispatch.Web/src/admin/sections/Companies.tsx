import type { FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { CategoryChecks } from "../CategoryChecks";
import { OwnedNumbers } from "../OwnedNumbers";
import { CheckField, confirmDelete, FormActions, NumberField, SelectField, TextAreaField, TextField } from "../fields";
import { can, orNull, useForm, useList, useOne, useWrite } from "../useCrud";
import type { AdminClient, AdminCompany, AdminPaymentType, AdminTariff, CompanyRequest, CompanyType } from "../types";
import { q } from "../../api/client";

import { AuditHistory } from "../../components/AuditHistory";
import { t } from "../../i18n";
export function Companies({ sel, go }: SectionProps) {
  const one = useOne<AdminCompany>(typeof sel === "number" ? `/api/companies/${sel}` : null);
  const canWrite = can("supervisor");
  return (
    <Split missing={one.error} hint={t("Select a company (hotel, firm…), or add a new one.")}
      list={<ListPane<AdminCompany> name="companies" searchPlaceholder={t("Name, short name or tax number")}
        url={(search, _f, pageSize) => `/api/companies?${q({ search, pageSize })}`}
        row={c => ({
          title: c.name,
          sub: [c.shortName, c.category, c.defaultTariff, c.discountPercent ? `−${c.discountPercent}%` : null].filter(Boolean).join(" · "),
          badge: c.delayedPayment ? <Badge kind="ok">{t("invoice")}</Badge> : null,
        })}
        getId={c => c.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t("New company")} />}>
      {sel === "new" && <CompanyForm key="new" company={null} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
      {typeof sel === "number" && one.data && (
        <>
          <CompanyForm key={one.data.id} company={one.data} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />
          <CategoryChecks url={`/api/companies/${sel}/categories`} title={t("Special requests")} canWrite={canWrite} />
          <OwnedNumbers owner={{ companyId: sel }} />
          <CompanyClients companyId={sel} />
          {can("supervisor") && <AuditHistory entity="companies" id={sel} />}
        </>
      )}
    </Split>
  );
}

function CompanyForm({ company: c, canWrite, onSaved, onDeleted }: {
  company: AdminCompany | null; canWrite: boolean; onSaved: (id: number) => void; onDeleted: () => void;
}) {
  const write = useWrite();
  const tariffs = useList<AdminTariff>(["tariffs-all"], "/api/tariffs");
  const payments = useList<AdminPaymentType>(["payments-all"], "/api/paymenttypes");
  const { values: v, set } = useForm({
    name: c?.name ?? "", shortName: c?.shortName ?? "", category: c?.category ?? "", companyType: (c?.companyType ?? "External") as CompanyType | null,
    phone: c?.phone ?? "", email: c?.email ?? "", address: c?.address ?? "", postCode: c?.postCode ?? "", taxId: c?.taxId ?? "", delayedPayment: c?.delayedPayment ?? false,
    defaultPaymentTypeId: c?.defaultPaymentTypeId ?? null, defaultTariffId: c?.defaultTariffId ?? null,
    discountPercent: c?.discountPercent ?? null, signatureRequired: c?.signatureRequired ?? false,
    taxableEntity: c?.taxableEntity ?? false, defaultTaxRate: c?.defaultTaxRate ?? null, notes: c?.notes ?? "",
  });

  async function submit(e: FormEvent) {
    e.preventDefault();
    const body: CompanyRequest = {
      name: v.name.trim(), shortName: orNull(v.shortName), category: orNull(v.category), companyType: v.companyType ?? "External",
      phone: orNull(v.phone), email: orNull(v.email), address: orNull(v.address), postCode: orNull(v.postCode), taxId: orNull(v.taxId), delayedPayment: v.delayedPayment,
      defaultPaymentTypeId: v.defaultPaymentTypeId, defaultTariffId: v.defaultTariffId, discountPercent: v.discountPercent,
      signatureRequired: v.signatureRequired, taxableEntity: v.taxableEntity, defaultTaxRate: v.defaultTaxRate, notes: orNull(v.notes),
    };
    try {
      if (c) await write.run(`/api/companies/${c.id}`, "PUT", body, t("Company saved"));
      else onSaved((await write.run<AdminCompany>("/api/companies", "POST", body, t("Company created"))).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{c ? c.name : t("New company")}</h2></div>
      <div className="form-grid">
        <TextField label={t("Name")} value={v.name} onChange={set("name")} required maxLength={200} disabled={ro} />
        <TextField label={t("Short name")} value={v.shortName} onChange={set("shortName")} maxLength={50} disabled={ro} />
        <TextField label={t("Category")} value={v.category} onChange={set("category")} maxLength={50} disabled={ro} placeholder={t("hotel, hospital…")} />
        <SelectField label={t("Type")} value={v.companyType} onChange={set("companyType")} disabled={ro}
          options={[["External", t("External (customer)")], ["Internal", t("Internal (own)")]]} />
        <TextField label={t("Phone")} value={v.phone} onChange={set("phone")} maxLength={30} disabled={ro} type="tel" />
        <TextField label={t("E-mail")} value={v.email} onChange={set("email")} maxLength={200} disabled={ro} type="email" />
        <TextField label={t("Address")} value={v.address} onChange={set("address")} maxLength={300} disabled={ro}
          hint={t("Used as pickup when the company calls")} />
        <TextField label={t("Post code")} value={v.postCode} onChange={set("postCode")} maxLength={10} disabled={ro} />
        <TextField label={t("Tax number")} value={v.taxId} onChange={set("taxId")} maxLength={20} disabled={ro} />
        <SelectField label={t("Default tariff")} value={v.defaultTariffId} onChange={set("defaultTariffId")} disabled={ro} empty={t("Default tariff")}
          options={(tariffs.data?.items ?? []).map(tItem => [tItem.id, tItem.name])} />
        <SelectField label={t("Default payment")} value={v.defaultPaymentTypeId} onChange={set("defaultPaymentTypeId")} disabled={ro} empty={t("None")}
          options={(payments.data?.items ?? []).map(p => [p.id, p.name])} />
        <NumberField label={t("Discount %")} value={v.discountPercent} onChange={set("discountPercent")} min={0} max={100} step={0.01} disabled={ro} />
        <NumberField label={t("Tax rate %")} value={v.defaultTaxRate} onChange={set("defaultTaxRate")} min={0} max={100} step={0.01} disabled={ro} />
        <TextAreaField label={t("Notes for dispatchers")} value={v.notes} onChange={set("notes")} disabled={ro} />
        <CheckField label={t("Delayed payment (invoice)")} checked={v.delayedPayment} onChange={set("delayedPayment")} disabled={ro} />
        <CheckField label={t("Signature required")} checked={v.signatureRequired} onChange={set("signatureRequired")} disabled={ro} />
        <CheckField label={t("Taxable entity")} checked={v.taxableEntity} onChange={set("taxableEntity")} disabled={ro} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!c}
        onDelete={c ? () => confirmDelete(t("company {name} (its phone numbers become unassigned)", { name: c.name }))
          && write.run(`/api/companies/${c.id}`, "DELETE", undefined, t("Company deleted")).then(onDeleted, () => {}) : undefined} />
    </form>
  );
}

function CompanyClients({ companyId }: { companyId: number }) {
  const list = useList<AdminClient>(["company-clients"], `/api/clients?${q({ companyId, pageSize: 100 })}`);
  if (!list.data?.items.length) return null;
  return (
    <section className="sub">
      <div className="sub-head"><h3>{t("Clients of this company")}</h3></div>
      <ul className="plain">
        {list.data.items.map(c => <li key={c.id}><a href={`#clients/${c.id}`}>{c.name}</a>{c.isVip && <span className="badge-s warn">{t("VIP")}</span>}</li>)}
      </ul>
    </section>
  );
}

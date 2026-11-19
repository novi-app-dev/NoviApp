import { useState, type FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { confirmDelete, EntityPicker, FormActions, TextField, type Picked } from "../fields";
import { can, orNull, useOne, useWrite } from "../useCrud";
import { clientPicker, companyPicker } from "./pickers";
import type { AdminPhoneNumber, PhoneNumberRequest } from "../types";
import { q } from "../../api/client";
import { dateTime } from "../../format";

import { t } from "../../i18n";
type OwnerKind = "none" | "client" | "company";

export function PhoneNumbers({ sel, go }: SectionProps) {
  const one = useOne<AdminPhoneNumber>(typeof sel === "number" ? `/api/phone-numbers/${sel}` : null);
  const canWrite = can("staff");
  return (
    <Split missing={one.error} hint={t("Select a number to assign it to a client or company, or add one by hand.")}
      list={<ListPane<AdminPhoneNumber> name="phone-numbers" searchPlaceholder={t("Start of the number, e.g. 041 12")}
        url={(search, unassigned, pageSize) => `/api/phone-numbers?${q({ search, unassigned: unassigned || null, pageSize })}`}
        filterLabel={t("Only numbers without an owner")}
        row={n => ({
          title: <>{n.phone}{n.label && <span className="muted"> · {n.label}</span>}</>,
          sub: `${n.client ?? n.company ?? t("no owner")} · ${t("{n} calls", { n: n.callCount })}, ${t("{n} rides", { n: n.successCount })}`,
          badge: !n.client && !n.company ? <Badge kind="muted">{t("unknown")}</Badge> : null,
        })}
        getId={n => n.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t("Add number")} />}>
      {sel === "new" && <NumberForm key="new" number={null} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
      {typeof sel === "number" && one.data &&
        <NumberForm key={one.data.id} number={one.data} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
    </Split>
  );
}

function NumberForm({ number: n, canWrite, onSaved, onDeleted }: {
  number: AdminPhoneNumber | null; canWrite: boolean; onSaved: (id: number) => void; onDeleted: () => void;
}) {
  const write = useWrite();
  const [phone, setPhone] = useState(n?.phone ?? "");
  const [label, setLabel] = useState(n?.label ?? "");
  const [kind, setKind] = useState<OwnerKind>(n?.clientId ? "client" : n?.companyId ? "company" : "none");
  const [client, setClient] = useState<Picked | null>(n?.clientId ? { id: n.clientId, name: n.client ?? `#${n.clientId}` } : null);
  const [company, setCompany] = useState<Picked | null>(n?.companyId ? { id: n.companyId, name: n.company ?? `#${n.companyId}` } : null);

  async function submit(e: FormEvent) {
    e.preventDefault();
    // a number belongs to a client OR a company (API rule)
    const body: PhoneNumberRequest = {
      phone: phone.trim(), label: orNull(label),
      clientId: kind === "client" ? client?.id ?? null : null,
      companyId: kind === "company" ? company?.id ?? null : null,
    };
    try {
      if (n) await write.run(`/api/phone-numbers/${n.id}`, "PUT", body, t("Number saved"));
      else onSaved((await write.run<AdminPhoneNumber>("/api/phone-numbers", "POST", body, t("Number added"))).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{n ? n.phone : t("New phone number")}</h2></div>
      <div className="form-grid">
        <TextField label={t("Phone")} value={phone} onChange={setPhone} required maxLength={30} disabled={ro} type="tel"
          hint={t("Any format; stored as +386…")} />
        <TextField label={t("Label")} value={label} onChange={setLabel} maxLength={100} disabled={ro} placeholder={t("reception, night desk…")} />
        <fieldset className="owner wide" disabled={ro}>
          <legend>{t("Belongs to")}</legend>
          {(["none", "client", "company"] as OwnerKind[]).map(k => (
            <label key={k} className="check"><input type="radio" name="owner" checked={kind === k} onChange={() => setKind(k)} />
              {k === "none" ? t("Nobody (unknown caller)") : k === "client" ? t("Client") : t("Company")}</label>
          ))}
        </fieldset>
        {kind === "client" && <EntityPicker label={t("Client")} value={client} onChange={setClient} disabled={ro} {...clientPicker} />}
        {kind === "company" && <EntityPicker label={t("Company")} value={company} onChange={setCompany} disabled={ro} {...companyPicker} />}
      </div>
      {n && (
        <p className="muted small">
          {t("{calls} calls, {rides} rides · first call {first} · last call {last}", { calls: n.callCount, rides: n.successCount, first: dateTime(n.firstCallAt), last: dateTime(n.lastCallAt), n: n.callCount })}
        </p>
      )}
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!n}
        onDelete={n ? () => confirmDelete(t("number {phone} and its calls from the last month", { phone: n.phone }))
          && write.run(`/api/phone-numbers/${n.id}`, "DELETE", undefined, t("Number deleted")).then(onDeleted, () => {}) : undefined} />
    </form>
  );
}

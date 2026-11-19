import { useState, type FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { OwnedNumbers } from "../OwnedNumbers";
import { CheckField, confirmDelete, EntityPicker, FormActions, TextAreaField, TextField, type Picked } from "../fields";
import { can, orNull, useForm, useOne, useWrite } from "../useCrud";
import { companyPicker } from "./pickers";
import type { AdminClient, ClientRequest } from "../types";
import { q } from "../../api/client";

import { t } from "../../i18n";
export function Clients({ sel, go }: SectionProps) {
  const one = useOne<AdminClient>(typeof sel === "number" ? `/api/clients/${sel}` : null);
  const canWrite = can("staff");
  return (
    <Split missing={one.error} hint={t("Select a client, or add a new one.")}
      list={<ListPane<AdminClient> name="clients" searchPlaceholder={t("Name")}
        url={(search, _f, pageSize) => `/api/clients?${q({ search, pageSize })}`}
        row={c => ({
          title: c.name,
          sub: [c.company, c.address].filter(Boolean).join(" · "),
          badge: c.isBlocked ? <Badge kind="danger">{t("blocked")}</Badge> : c.isVip ? <Badge kind="warn">{t("VIP")}</Badge> : null,
        })}
        getId={c => c.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t(t("New client"))} />}>
      {sel === "new" && <ClientForm key="new" client={null} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
      {typeof sel === "number" && one.data && (
        <>
          <ClientForm key={one.data.id} client={one.data} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />
          <OwnedNumbers owner={{ clientId: sel }} />
        </>
      )}
    </Split>
  );
}

function ClientForm({ client: c, canWrite, onSaved, onDeleted }: {
  client: AdminClient | null; canWrite: boolean; onSaved: (id: number) => void; onDeleted: () => void;
}) {
  const write = useWrite();
  const { values: v, set } = useForm({
    name: c?.name ?? "", address: c?.address ?? "", notes: c?.notes ?? "", isVip: c?.isVip ?? false, isBlocked: c?.isBlocked ?? false,
  });
  const [company, setCompany] = useState<Picked | null>(c?.companyId ? { id: c.companyId, name: c.company ?? `#${c.companyId}` } : null);

  async function submit(e: FormEvent) {
    e.preventDefault();
    const body: ClientRequest = {
      name: v.name.trim(), companyId: company?.id ?? null, address: orNull(v.address), notes: orNull(v.notes),
      isVip: v.isVip, isBlocked: v.isBlocked,
    };
    try {
      if (c) await write.run(`/api/clients/${c.id}`, "PUT", body, t("Client saved"));
      else onSaved((await write.run<AdminClient>("/api/clients", "POST", body, t("Client created"))).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{c ? c.name : t("New client")}</h2></div>
      <div className="form-grid">
        <TextField label={t("Name")} value={v.name} onChange={set("name")} required maxLength={200} disabled={ro} />
        <EntityPicker label={t("Company")} value={company} onChange={setCompany} disabled={ro} {...companyPicker}
          hint={t("Rides then get the company's tariff, payment and discount")} />
        <TextField label={t("Address")} value={v.address} onChange={set("address")} maxLength={300} disabled={ro}
          hint={t("Used as pickup when the client calls")} />
        <TextAreaField label={t("Notes for dispatchers")} value={v.notes} onChange={set("notes")} disabled={ro} />
        <CheckField label={t("VIP")} checked={v.isVip} onChange={set("isVip")} disabled={ro} />
        <CheckField label={t("Blocked (warn dispatchers)")} checked={v.isBlocked} onChange={set("isBlocked")} disabled={ro} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!c}
        onDelete={c ? () => confirmDelete(t("client {name} (their phone numbers become unassigned)", { name: c.name }))
          && write.run(`/api/clients/${c.id}`, "DELETE", undefined, t("Client deleted")).then(onDeleted, () => {}) : undefined} />
    </form>
  );
}

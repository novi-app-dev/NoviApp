import { useState, type FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { OwnedNumbers } from "../OwnedNumbers";
import { CheckField, confirmDelete, EntityPicker, FormActions, TextAreaField, TextField, type Picked } from "../fields";
import { can, orNull, useForm, useOne, useWrite } from "../useCrud";
import { companyPicker } from "./pickers";
import type { AdminClient, ClientRequest } from "../types";
import { q } from "../../api/client";

export function Clients({ sel, go }: SectionProps) {
  const one = useOne<AdminClient>(typeof sel === "number" ? `/api/clients/${sel}` : null);
  const canWrite = can("staff");
  return (
    <Split missing={one.error} hint="Select a client, or add a new one."
      list={<ListPane<AdminClient> name="clients" searchPlaceholder="Name"
        url={(search, _f, pageSize) => `/api/clients?${q({ search, pageSize })}`}
        row={c => ({
          title: c.name,
          sub: [c.company, c.address].filter(Boolean).join(" · "),
          badge: c.isBlocked ? <Badge kind="danger">blocked</Badge> : c.isVip ? <Badge kind="warn">VIP</Badge> : null,
        })}
        getId={c => c.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel="New client" />}>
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
      if (c) await write.run(`/api/clients/${c.id}`, "PUT", body, "Client saved");
      else onSaved((await write.run<AdminClient>("/api/clients", "POST", body, "Client created")).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{c ? c.name : "New client"}</h2></div>
      <div className="form-grid">
        <TextField label="Name" value={v.name} onChange={set("name")} required maxLength={200} disabled={ro} />
        <EntityPicker label="Company" value={company} onChange={setCompany} disabled={ro} {...companyPicker}
          hint="Rides then get the company's tariff, payment and discount" />
        <TextField label="Address" value={v.address} onChange={set("address")} maxLength={300} disabled={ro}
          hint="Used as pickup when the client calls" />
        <TextAreaField label="Notes for dispatchers" value={v.notes} onChange={set("notes")} disabled={ro} />
        <CheckField label="VIP" checked={v.isVip} onChange={set("isVip")} disabled={ro} />
        <CheckField label="Blocked (warn dispatchers)" checked={v.isBlocked} onChange={set("isBlocked")} disabled={ro} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!c}
        onDelete={c ? () => confirmDelete(`client ${c.name} (their phone numbers become unassigned)`)
          && write.run(`/api/clients/${c.id}`, "DELETE", undefined, "Client deleted").then(onDeleted, () => {}) : undefined} />
    </form>
  );
}

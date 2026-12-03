import type { FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { CheckField, confirmDelete, FormActions, TextField } from "../fields";
import { can, useForm, useOne, useWrite } from "../useCrud";
import type { AdminPaymentType, PaymentTypeRequest } from "../types";

import { AuditHistory } from "../../components/AuditHistory";
import { t } from "../../i18n";
export function PaymentTypes({ sel, go }: SectionProps) {
  const one = useOne<AdminPaymentType>(typeof sel === "number" ? `/api/paymenttypes/${sel}` : null);
  const canWrite = can("admin");
  return (
    <Split missing={one.error} hint={t("Select a payment type, or add a new one.")}
      list={<ListPane<AdminPaymentType> name="paymenttypes" url={() => "/api/paymenttypes"}
        localSearch={(p, s) => `${p.code} ${p.name}`.toLowerCase().includes(s)}
        row={p => ({
          title: <>{p.name} <span className="muted">({p.code})</span></>,
          badge: <>{!p.callCenter && <Badge kind="muted">{t("not call center")}</Badge>}{!p.user && <Badge kind="muted">{t("not in app")}</Badge>}</>,
        })}
        getId={p => p.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t("New payment type")} />}>
      {sel === "new" && <PaymentForm key="new" item={null} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
      {typeof sel === "number" && one.data &&
        <>
          <PaymentForm key={one.data.id} item={one.data} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />
          {can("supervisor") && <AuditHistory entity="paymenttypes" id={sel} />}
        </>}
    </Split>
  );
}

function PaymentForm({ item: p, canWrite, onSaved, onDeleted }: {
  item: AdminPaymentType | null; canWrite: boolean; onSaved: (id: number) => void; onDeleted: () => void;
}) {
  const write = useWrite();
  const { values: v, set } = useForm({ code: p?.code ?? "", name: p?.name ?? "", callCenter: p?.callCenter ?? true, user: p?.user ?? true });

  async function submit(e: FormEvent) {
    e.preventDefault();
    const body: PaymentTypeRequest = { code: v.code.trim().toUpperCase(), name: v.name.trim(), callCenter: v.callCenter, user: v.user };
    try {
      if (p) await write.run(`/api/paymenttypes/${p.id}`, "PUT", body, t("Payment type saved"));
      else onSaved((await write.run<AdminPaymentType>("/api/paymenttypes", "POST", body, t("Payment type created"))).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{p ? p.name : t("New payment type")}</h2></div>
      <div className="form-grid">
        <TextField label={t("Code")} value={v.code} onChange={set("code")} required maxLength={20} disabled={ro} placeholder={t("CASH")} />
        <TextField label={t("Name")} value={v.name} onChange={set("name")} required maxLength={50} disabled={ro} />
        <CheckField label={t("Call center can choose it")} checked={v.callCenter} onChange={set("callCenter")} disabled={ro} />
        <CheckField label={t("Customers can choose it in the app")} checked={v.user} onChange={set("user")} disabled={ro} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!p}
        onDelete={p ? () => confirmDelete(t("payment type {name}", { name: p.name }))
          && write.run(`/api/paymenttypes/${p.id}`, "DELETE", undefined, t("Payment type deleted")).then(onDeleted, () => {}) : undefined} />
    </form>
  );
}

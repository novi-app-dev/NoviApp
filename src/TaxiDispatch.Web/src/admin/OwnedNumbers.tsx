import { useState, type FormEvent } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { api, ApiError, q } from "../api/client";
import { useToast } from "../components/Toast";
import type { AdminPhoneNumber } from "./types";
import { useList, useWrite } from "./useCrud";

import { t } from "../i18n";
/** Phone numbers of a client or company, with "add number" (a number belongs to one owner only). */
export function OwnedNumbers({ owner }: { owner: { clientId: number } | { companyId: number } }) {
  const list = useList<AdminPhoneNumber>(["owned-numbers"], `/api/phone-numbers?${q({ ...owner, pageSize: 100 })}`);
  const write = useWrite();
  const qc = useQueryClient();
  const toast = useToast();
  const [phone, setPhone] = useState("");
  const [label, setLabel] = useState("");

  /**
   * Adds the number. A caller who has phoned before is already in the directory (409): then an unowned number is
   * assigned here, and a number owned by someone else is reported instead of being taken over.
   */
  async function add(e: FormEvent) {
    e.preventDefault();
    const body = { phone: phone.trim(), label: label.trim() || null, clientId: null, companyId: null, ...owner };
    try {
      try {
        await api("/api/phone-numbers", { method: "POST", body });
        toast(t("Number added"), "success");
      } catch (err) {
        if (!(err instanceof ApiError && err.status === 409)) throw err;
        const found = await api<{ items: AdminPhoneNumber[] }>(`/api/phone-numbers?${q({ search: phone, pageSize: 5 })}`);
        const existing = found.items.find(n => n.phone.replace(/\D/g, "").endsWith(phone.replace(/\D/g, "").replace(/^0/, "")));
        if (!existing) throw err;
        if (existing.client || existing.company) throw new Error(t("{phone} already belongs to {owner}", { phone: existing.phone, owner: existing.client ?? existing.company }));
        await write.run(`/api/phone-numbers/${existing.id}`, "PUT", { ...body, phone: existing.phone, label: body.label ?? existing.label },
          t("{phone} ({n} calls) assigned", { phone: existing.phone, n: existing.callCount }));
      }
      qc.invalidateQueries();
      setPhone(""); setLabel("");
    } catch (err) {
      toast((err as Error).message, "error");
    }
  }

  return (
    <section className="sub">
      <div className="sub-head"><h3>{t("Phone numbers")}</h3></div>
      {list.data?.items.length === 0 && <p className="muted small">{t("No numbers yet. Calls from these numbers will show this caller.")}</p>}
      <ul className="plain">
        {list.data?.items.map(n => (
          <li key={n.id}>
            <a href={`#phone-numbers/${n.id}`}>{n.phone}</a>{n.label && <span className="muted"> · {n.label}</span>}
            <span className="muted small"> · {t("{n} calls", { n: n.callCount })}</span>
          </li>
        ))}
      </ul>
      <form className="inline-add" onSubmit={add}>
        <input placeholder={t("Phone, e.g. 01 234 56 78")} value={phone} onChange={e => setPhone(e.target.value)} required aria-label={t("New phone number")} />
        <input placeholder={t("Label (reception…)")} value={label} onChange={e => setLabel(e.target.value)} maxLength={100} aria-label={t("Label")} />
        <button disabled={write.busy}>{t("Add number")}</button>
      </form>
      <p className="muted small">{t("A number that has called before is linked here if nobody owns it yet.")}</p>
    </section>
  );
}

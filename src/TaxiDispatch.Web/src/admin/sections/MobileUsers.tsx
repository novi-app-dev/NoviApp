import { useState, type FormEvent } from "react";
import { useQuery } from "@tanstack/react-query";
import { Split, type SectionProps } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { CheckField, EntityPicker, FormActions, TextField, type Picked } from "../fields";
import { can, orNull, useForm, useOne, useWrite } from "../useCrud";
import { clientPicker } from "./pickers";
import { api, q } from "../../api/client";
import { AddressInput, emptyAddr, type Addr } from "../../components/AddressInput";
import { dateTime } from "../../format";

import { t } from "../../i18n";

export interface MobileUser {
  id: number; phone: string; name: string; surname: string; email: string | null; hasPassword: boolean;
  phoneVerifiedAt: string | null; blocked: boolean; active: boolean; lastLoginAt: string | null;
  phoneNumberId: number | null; clientId: number | null; client: string | null; addressCount: number;
  createdAt: string; updatedAt: string | null;
}
interface MobileAddress { id: number; label: string; address: string; lat: number | null; lng: number | null }

/** Customers of the mobile app: read any staff, change Supervisor; deactivated, never deleted. */
export function MobileUsers({ sel, go }: SectionProps) {
  const one = useOne<MobileUser>(typeof sel === "number" ? `/api/mobile-users/${sel}` : null);
  const canWrite = can("supervisor");
  return (
    <Split missing={one.error} hint={t("Customers who order through the mobile app. Select one, or add a new one.")}
      list={<ListPane<MobileUser> name="mobile-users" searchPlaceholder={t("Name, phone or e-mail")}
        url={(search, inactive, pageSize) => `/api/mobile-users?${q({ search, includeInactive: inactive, pageSize })}`}
        filterLabel={t("Show inactive app users")}
        row={m => ({
          title: `${m.surname} ${m.name}`,
          sub: [m.phone, m.email, m.client].filter(Boolean).join(" · "),
          badge: !m.active ? <Badge kind="muted">{t("inactive")}</Badge> : m.blocked ? <Badge kind="danger">{t("blocked")}</Badge>
            : !m.phoneVerifiedAt ? <Badge kind="warn">{t("not verified")}</Badge> : null,
        })}
        getId={m => m.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t("New app user")} />}>
      {sel === "new" && <MobileUserForm key="new" user={null} canWrite={canWrite} onSaved={go} />}
      {typeof sel === "number" && one.data && (
        <>
          <MobileUserForm key={one.data.id} user={one.data} canWrite={canWrite} onSaved={go} />
          <Addresses userId={one.data.id} canWrite={canWrite} />
        </>
      )}
    </Split>
  );
}

function MobileUserForm({ user: m, canWrite, onSaved }: { user: MobileUser | null; canWrite: boolean; onSaved: (id: number) => void }) {
  const write = useWrite();
  const { values: v, set } = useForm({
    phone: m?.phone ?? "", name: m?.name ?? "", surname: m?.surname ?? "", email: m?.email ?? "", password: "", blocked: m?.blocked ?? false,
  });
  const [client, setClient] = useState<Picked | null>(m?.clientId ? { id: m.clientId, name: m.client ?? `#${m.clientId}` } : null);

  async function submit(e: FormEvent) {
    e.preventDefault();
    const body = {
      phone: v.phone.trim(), name: v.name.trim(), surname: v.surname.trim(), email: orNull(v.email),
      password: v.password || null, clientId: client?.id ?? null, blocked: v.blocked,
    };
    try {
      if (m) await write.run(`/api/mobile-users/${m.id}`, "PUT", body, t("App user saved"));
      else onSaved((await write.run<MobileUser>("/api/mobile-users", "POST", body, t("App user created"))).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head">
        <h2>{m ? `${m.name} ${m.surname}` : t("New app user")}</h2>
        {m && !m.active && <Badge kind="muted">{t("inactive")}</Badge>}
      </div>
      <div className="form-grid">
        <TextField label={t("Phone")} value={v.phone} onChange={set("phone")} required maxLength={30} disabled={ro}
          hint={t("Login in the app; linked to the same phone number the call center sees")} />
        <TextField label={t("Name")} value={v.name} onChange={set("name")} required maxLength={100} disabled={ro} />
        <TextField label={t("Surname")} value={v.surname} onChange={set("surname")} required maxLength={100} disabled={ro} />
        <TextField label={t("Email")} type="email" value={v.email} onChange={set("email")} maxLength={200} disabled={ro} />
        <TextField label={m?.hasPassword ? t("New password") : t("Password")} type="password" value={v.password}
          onChange={set("password")} disabled={ro} autoComplete="new-password"
          hint={m?.hasPassword ? t("Leave empty to keep the current password") : t("At least 8 characters; optional")} />
        <EntityPicker label={t("Client")} value={client} onChange={setClient} disabled={ro} {...clientPicker}
          hint={t("Optional: an existing client the app user belongs to")} />
        <CheckField label={t("Blocked (can't order in the app)")} checked={v.blocked} onChange={set("blocked")} disabled={ro} />
      </div>
      {m && (
        <p className="muted small">
          {m.phoneVerifiedAt ? t("Phone verified {date}", { date: dateTime(m.phoneVerifiedAt) }) : t("Phone not verified yet")}
          {" · "}{m.lastLoginAt ? t("last login {date}", { date: dateTime(m.lastLoginAt) }) : t("never logged in")}
          {" · "}{t("registered {date}", { date: dateTime(m.createdAt) })}
        </p>
      )}
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!m}>
        {m && (m.active
          ? <button type="button" disabled={write.busy}
              onClick={() => window.confirm(t("Deactivate {name}? They can't use the app until activated again.", { name: `${m.name} ${m.surname}` }))
                && write.run(`/api/mobile-users/${m.id}/deactivate`, "POST", undefined, t("App user deactivated")).catch(() => {})}>{t("Deactivate")}</button>
          : <button type="button" disabled={write.busy}
              onClick={() => write.run(`/api/mobile-users/${m.id}/activate`, "POST", undefined, t("App user activated")).catch(() => {})}>{t("Activate")}</button>)}
      </FormActions>
    </form>
  );
}

/** Favourite addresses ("Home", "Work"…): address search like the order form (saved places first, then the map). */
function Addresses({ userId, canWrite }: { userId: number; canWrite: boolean }) {
  const write = useWrite();
  const list = useQuery({ queryKey: ["admin", "mobile-addresses", userId], queryFn: () => api<MobileAddress[]>(`/api/mobile-users/${userId}/addresses`) });
  const [editing, setEditing] = useState<number | "new" | null>(null);
  const [label, setLabel] = useState("");
  const [addr, setAddr] = useState<Addr>(emptyAddr);

  function start(a: MobileAddress | null) {
    setEditing(a ? a.id : "new");
    setLabel(a?.label ?? "");
    setAddr(a ? { text: a.address, lat: a.lat, lng: a.lng } : emptyAddr);
  }

  async function save(e: FormEvent) {
    e.preventDefault();
    const body = { label: label.trim(), address: addr.text.trim(), lat: addr.lat, lng: addr.lng };
    try {
      if (editing === "new") await write.run(`/api/mobile-users/${userId}/addresses`, "POST", body, t("Address saved"));
      else await write.run(`/api/mobile-users/${userId}/addresses/${editing}`, "PUT", body, t("Address saved"));
      setEditing(null);
    } catch { /* toast shown */ }
  }

  return (
    <section className="record">
      <div className="record-head">
        <h3>{t("Favourite addresses")}</h3>
        {canWrite && editing == null && <button type="button" onClick={() => start(null)}>{t("Add address")}</button>}
      </div>
      {list.data?.length === 0 && editing == null && <p className="muted small">{t("No saved addresses.")}</p>}
      {(list.data?.length ?? 0) > 0 && (
        <table className="grid">
          <tbody>
            {list.data!.map(a => (
              <tr key={a.id}>
                <td><b>{a.label}</b></td>
                <td>{a.address}{a.lat == null && <span className="warn small">{" "}{t("(location unknown)")}</span>}</td>
                {canWrite && (
                  <td className="nowrap">
                    <button type="button" className="small" onClick={() => start(a)}>{t("Edit")}</button>{" "}
                    <button type="button" className="small danger" onClick={() => window.confirm(t("Delete address {label}?", { label: a.label }))
                      && write.run(`/api/mobile-users/${userId}/addresses/${a.id}`, "DELETE", undefined, t("Address deleted")).catch(() => {})}>
                      {t("Delete")}</button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {editing != null && (
        <form className="form-grid address-form" onSubmit={save}>
          <TextField label={t("Label")} value={label} onChange={setLabel} required maxLength={50} placeholder={t("Home")} />
          <AddressInput label={t("Address")} value={addr} onChange={setAddr} required />
          <div className="actions">
            <button className="primary" disabled={write.busy}>{t("Save")}</button>
            <button type="button" onClick={() => setEditing(null)}>{t("Cancel")}</button>
          </div>
        </form>
      )}
    </section>
  );
}

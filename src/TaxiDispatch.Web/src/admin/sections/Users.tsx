import { useState, type FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { CheckField, EntityPicker, FormActions, SelectField, TextField, type Picked } from "../fields";
import { companyPicker } from "./pickers";
import { PARTNER_ROLES } from "../../partnerRoles";
import { can, useForm, useList, useOne, useWrite } from "../useCrud";
import type { AdminUser, Role } from "../types";
import { auth } from "../../api/client";
import { AuditHistory } from "../../components/AuditHistory";

import { t, locale, LANGUAGES } from "../../i18n";
/** Staff logins. Supervisors see the list; only admins change it. Users are disabled, never deleted. */
export function Users({ sel, go }: SectionProps) {
  const one = useOne<AdminUser>(typeof sel === "number" ? `/api/users/${sel}` : null);
  const canWrite = can("admin");
  return (
    <Split missing={one.error} hint={t("Select a user, or add a new one.")}
      list={<ListPane<AdminUser> name="users" url={() => "/api/users?includeDisabled=true"}
        localSearch={(u, s) => `${u.username} ${u.fullName}`.toLowerCase().includes(s)}
        row={u => ({
          title: <>{u.fullName} <span className="muted">({u.username})</span></>,
          sub: [u.role, u.company, u.extension ? t("ext. {ext}", { ext: u.extension }) : null].filter(Boolean).join(" · "),
          badge: !u.isActive ? <Badge kind="muted">{t("disabled")}</Badge>
            : u.lockedUntil ? <Badge kind="warn">{t("locked")}</Badge> : null,
          dim: !u.isActive,
        })}
        getId={u => u.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t(t("New user"))} />}>
      {sel === "new" && <UserForm key="new" user={null} canWrite={canWrite} onSaved={go} />}
      {typeof sel === "number" && one.data && (
        <>
          <UserForm key={one.data.id} user={one.data} canWrite={canWrite} onSaved={go} />
          {can("admin") && <AuditHistory entity="users" id={sel} />}
        </>
      )}
    </Split>
  );
}

function UserForm({ user: u, canWrite, onSaved }: { user: AdminUser | null; canWrite: boolean; onSaved: (id: number) => void }) {
  const write = useWrite();
  const roles = useList<Role>(["roles"], "/api/roles");
  const { values: v, set, setValues } = useForm({
    username: u?.username ?? "", fullName: u?.fullName ?? "", roleId: u?.roleId ?? null as number | null, password: "",
    extension: u?.extension ?? "", language: (u?.language ?? "en") as string | null,
    partnerCanSeeRides: u?.partnerCanSeeRides ?? false,
  });
  const [company, setCompany] = useState<Picked | null>(u?.companyId ? { id: u.companyId, name: u.company ?? `#${u.companyId}` } : null);
  const self = u != null && auth.user()?.name === u.username;
  const roleName = roles.data?.items.find(r => r.id === v.roleId)?.role;
  const partner = roleName === PARTNER_ROLES.internal || roleName === PARTNER_ROLES.external;

  async function submit(e: FormEvent) {
    e.preventDefault();
    const partnerFields = {
      companyId: partner ? company?.id ?? null : null,
      partnerCanSeeRides: roleName === PARTNER_ROLES.internal && v.partnerCanSeeRides,
    };
    try {
      if (u) {
        await write.run(`/api/users/${u.id}`, "PUT",
          { username: v.username.trim(), fullName: v.fullName.trim(), roleId: v.roleId, newPassword: v.password || null,
            extension: v.extension.trim(), language: v.language ?? "en", ...partnerFields }, t("User saved"));
        setValues(s => ({ ...s, password: "" }));
      } else {
        onSaved((await write.run<AdminUser>("/api/users", "POST",
          { username: v.username.trim(), fullName: v.fullName.trim(), roleId: v.roleId, password: v.password,
            extension: v.extension.trim() || null, language: v.language ?? "en", ...partnerFields }, t("User created"))).id);
      }
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head">
        <h2>{u ? u.fullName : t("New user")}</h2>
        {u && !u.isActive && <Badge kind="muted">{t("disabled since {date}", { date: new Date(u.disabledAt!).toLocaleDateString(locale()) })}</Badge>}
        {u?.lockedUntil && <Badge kind="warn">{t("locked until {time} (too many wrong passwords)",
          { time: new Date(u.lockedUntil).toLocaleTimeString(locale(), { hour: "2-digit", minute: "2-digit" }) })}</Badge>}
      </div>
      <div className="form-grid">
        <TextField label={t("Username")} value={v.username} onChange={set("username")} required maxLength={50} disabled={ro} />
        <TextField label={t("Full name")} value={v.fullName} onChange={set("fullName")} required maxLength={200} disabled={ro} />
        <SelectField label={t("Role")} value={v.roleId} onChange={set("roleId")} required disabled={ro}
          options={(roles.data?.items ?? []).map(r => [r.id, r.role])} />
        {partner && <EntityPicker label={t("Company")} value={company} onChange={setCompany} disabled={ro}
          hint={roleName === PARTNER_ROLES.internal ? t("Internal company (driver firm) whose cars, drivers and vehicles this user sees")
            : t("External company (e.g. a hotel) whose rides this user orders and sees")} {...companyPicker} />}
        {roleName === PARTNER_ROLES.internal && <CheckField label={t("May see the rides of the company's drivers")}
          checked={v.partnerCanSeeRides} onChange={set("partnerCanSeeRides")} disabled={ro} />}
        <TextField label={t("Phone extension")} value={v.extension} onChange={set("extension")} maxLength={20} disabled={ro}
          hint={t("Calls ringing on this extension pop up on this user's call center")} />
        <SelectField<string> label={t("Language")} value={v.language} onChange={set("language")} required disabled={ro}
          options={LANGUAGES} />
        {!ro && <TextField label={u ? t("New password") : t("Password")} value={v.password} onChange={set("password")} type="password"
          autoComplete="new-password" required={!u} hint={u ? t("At least 8 characters · leave empty to keep") : t("At least 8 characters")} />}
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!u}>
        {u?.lockedUntil && <button type="button" disabled={write.busy}
          onClick={() => write.run(`/api/users/${u.id}/unlock`, "POST", undefined, t("User unlocked")).catch(() => {})}>{t("Unlock")}</button>}
        {u && !self && (u.isActive
          ? <button type="button" className="danger" disabled={write.busy}
              onClick={() => window.confirm(t("Disable {user}? They are logged out at once.", { user: u.username }))
                && write.run(`/api/users/${u.id}/disable`, "POST", undefined, t("User disabled")).catch(() => {})}>{t("Disable")}</button>
          : <button type="button" disabled={write.busy}
              onClick={() => write.run(`/api/users/${u.id}/enable`, "POST", undefined, t("User enabled")).catch(() => {})}>{t("Enable")}</button>)}
      </FormActions>
    </form>
  );
}

import type { FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { FormActions, SelectField, TextField } from "../fields";
import { can, useForm, useList, useOne, useWrite } from "../useCrud";
import type { AdminUser, Role } from "../types";
import { auth } from "../../api/client";

/** Staff logins. Supervisors see the list; only admins change it. Users are disabled, never deleted. */
export function Users({ sel, go }: SectionProps) {
  const one = useOne<AdminUser>(typeof sel === "number" ? `/api/users/${sel}` : null);
  const canWrite = can("admin");
  return (
    <Split missing={one.error} hint="Select a user, or add a new one."
      list={<ListPane<AdminUser> name="users" url={() => "/api/users?includeDisabled=true"}
        localSearch={(u, s) => `${u.username} ${u.fullName}`.toLowerCase().includes(s)}
        row={u => ({
          title: <>{u.fullName} <span className="muted">({u.username})</span></>,
          sub: u.extension ? `${u.role} · ext. ${u.extension}` : u.role,
          badge: u.isActive ? null : <Badge kind="muted">disabled</Badge>,
          dim: !u.isActive,
        })}
        getId={u => u.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel="New user" />}>
      {sel === "new" && <UserForm key="new" user={null} canWrite={canWrite} onSaved={go} />}
      {typeof sel === "number" && one.data && <UserForm key={one.data.id} user={one.data} canWrite={canWrite} onSaved={go} />}
    </Split>
  );
}

function UserForm({ user: u, canWrite, onSaved }: { user: AdminUser | null; canWrite: boolean; onSaved: (id: number) => void }) {
  const write = useWrite();
  const roles = useList<Role>(["roles"], "/api/roles");
  const { values: v, set, setValues } = useForm({
    username: u?.username ?? "", fullName: u?.fullName ?? "", roleId: u?.roleId ?? null as number | null, password: "",
    extension: u?.extension ?? "",
  });
  const self = u != null && auth.user()?.name === u.username;

  async function submit(e: FormEvent) {
    e.preventDefault();
    try {
      if (u) {
        await write.run(`/api/users/${u.id}`, "PUT",
          { username: v.username.trim(), fullName: v.fullName.trim(), roleId: v.roleId, newPassword: v.password || null,
            extension: v.extension.trim() }, "User saved");
        setValues(s => ({ ...s, password: "" }));
      } else {
        onSaved((await write.run<AdminUser>("/api/users", "POST",
          { username: v.username.trim(), fullName: v.fullName.trim(), roleId: v.roleId, password: v.password,
            extension: v.extension.trim() || null }, "User created")).id);
      }
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head">
        <h2>{u ? u.fullName : "New user"}</h2>
        {u && !u.isActive && <Badge kind="muted">disabled since {new Date(u.disabledAt!).toLocaleDateString("sl-SI")}</Badge>}
      </div>
      <div className="form-grid">
        <TextField label="Username" value={v.username} onChange={set("username")} required maxLength={50} disabled={ro} />
        <TextField label="Full name" value={v.fullName} onChange={set("fullName")} required maxLength={200} disabled={ro} />
        <SelectField label="Role" value={v.roleId} onChange={set("roleId")} required disabled={ro}
          options={(roles.data?.items ?? []).map(r => [r.id, r.role])} />
        <TextField label="Phone extension" value={v.extension} onChange={set("extension")} maxLength={20} disabled={ro}
          hint="Calls ringing on this extension pop up on this user's call center" />
        {!ro && <TextField label={u ? "New password" : "Password"} value={v.password} onChange={set("password")} type="password"
          autoComplete="new-password" required={!u} hint={u ? "At least 8 characters · leave empty to keep" : "At least 8 characters"} />}
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!u}>
        {u && !self && (u.isActive
          ? <button type="button" className="danger" disabled={write.busy}
              onClick={() => window.confirm(`Disable ${u.username}? They are logged out at once.`)
                && write.run(`/api/users/${u.id}/disable`, "POST", undefined, "User disabled").catch(() => {})}>Disable</button>
          : <button type="button" disabled={write.busy}
              onClick={() => write.run(`/api/users/${u.id}/enable`, "POST", undefined, "User enabled").catch(() => {})}>Enable</button>)}
      </FormActions>
    </form>
  );
}

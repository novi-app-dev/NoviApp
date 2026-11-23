import type { FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { ListPane } from "../ListPane";
import { FormActions, TextField } from "../fields";
import { can, useForm, useOne, useWrite } from "../useCrud";
import type { RideStatusRow } from "../../api/types";
import { statusColors } from "../../components/StatusBadge";

import { t } from "../../i18n";

/** What each row stands for (fixed: the rides' statuses map to the rows, see RideStatusInfo.IdFor in the API). */
const MEANING: Record<number, string> = {
  0: t("Ordered, waiting for a car"), 1: t("Not used"), 2: t("Car assigned, driving to the customer"),
  3: t("Customer picked up"), 4: t("Completed"), 5: t("Customer did not show up"),
  6: t("Cancelled after a car was assigned"), 7: t("Cancelled before any car was assigned"), 8: t("Not used (rides are never deleted)"),
};

/** Names and colours of the ride statuses (ride_statuses). Rows are fixed; Administrators rename and recolour them. */
export function RideStatuses({ sel, go }: SectionProps) {
  const one = useOne<RideStatusRow>(typeof sel === "number" ? `/api/ride-statuses/${sel}` : null);
  const canWrite = can("admin");
  return (
    <Split missing={one.error} hint={t("Names and colours of the ride statuses on the board, maps and ride search.")}
      list={<ListPane<RideStatusRow> name="ride-statuses" url={() => "/api/ride-statuses"}
        localSearch={(s, q) => s.name.toLowerCase().includes(q)}
        row={s => ({
          title: <><span className="status-badge" style={statusColors(s.color)}>{s.name}</span> <span className="muted">{s.id}</span></>,
          sub: MEANING[s.id],
        })}
        getId={s => s.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go} />}>
      {typeof sel === "number" && one.data && <StatusForm key={one.data.id} item={one.data} canWrite={canWrite} />}
    </Split>
  );
}

function StatusForm({ item: s, canWrite }: { item: RideStatusRow; canWrite: boolean }) {
  const write = useWrite();
  const { values: v, set } = useForm({ name: s.name, color: s.color });
  const hex = v.color.replace(/^#/, "").toUpperCase();
  const valid = /^[0-9A-F]{6}$/.test(hex);

  async function submit(e: FormEvent) {
    e.preventDefault();
    try {
      await write.run(`/api/ride-statuses/${s.id}`, "PUT", { name: v.name.trim(), color: hex }, t("Status saved"));
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{s.id} · {s.name}</h2></div>
      <p className="muted small">{MEANING[s.id]}</p>
      <div className="form-grid">
        <TextField label={t("Name")} value={v.name} onChange={set("name")} required maxLength={50} disabled={ro} />
        <div className="field">
          <label htmlFor="status-color">{t("Colour")}</label>
          <div className="row color-row">
            <input id="status-color" type="color" value={valid ? `#${hex}` : "#ffffff"} disabled={ro}
              onChange={e => set("color")(e.target.value.slice(1).toUpperCase())} />
            <input value={v.color} onChange={e => set("color")(e.target.value)} maxLength={7} disabled={ro}
              pattern="#?[0-9A-Fa-f]{6}" aria-label={t("Colour (hex)")} placeholder="D8BFD8" />
          </div>
        </div>
      </div>
      <p>{t("Preview")}: <span className="status-badge" style={statusColors(valid ? hex : undefined)}>{v.name || s.name}</span></p>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={false} />
    </form>
  );
}

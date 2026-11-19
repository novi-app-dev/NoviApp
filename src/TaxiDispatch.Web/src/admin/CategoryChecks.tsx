import { useEffect, useMemo, useState } from "react";
import { useCategories } from "../api/hooks";
import type { Category } from "../api/types";
import { useOne, useWrite } from "./useCrud";

import { t } from "../i18n";
interface Props {
  url: string;              // /api/drivers/12/categories (GET list, PUT replaces it)
  typeId?: number;          // 1 = Driver, 2 = Vehicle; none = all (company special requests)
  title: string;
  canWrite: boolean;
}

/** Category checkboxes for a driver, vehicle or company; Save replaces the whole list. */
export function CategoryChecks({ url, typeId, title, canWrite }: Props) {
  const all = useCategories();
  const current = useOne<Category[]>(url);
  const write = useWrite();
  const [checked, setChecked] = useState<number[] | null>(null);
  useEffect(() => { if (current.data) setChecked(current.data.map(c => c.id)); }, [current.data]);

  const groups = useMemo(() => {
    const map = new Map<string, Category[]>();
    for (const c of all.data ?? []) if (typeId == null || c.typeId === typeId) map.set(c.type, [...(map.get(c.type) ?? []), c]);
    return [...map.entries()];
  }, [all.data, typeId]);
  const dirty = checked != null && current.data != null
    && [...checked].sort().join() !== current.data.map(c => c.id).sort().join();

  return (
    <section className="sub">
      <div className="sub-head">
        <h3>{title}</h3>
        {canWrite && dirty && <button className="primary" disabled={write.busy}
          onClick={() => write.run(url, "PUT", checked, t("{what} saved", { what: title })).catch(() => {})}>{t("Save {what}", { what: title.toLowerCase() })}</button>}
      </div>
      {groups.length === 0 && all.data && <p className="muted small">{t("No categories defined (Admin → Categories).")}</p>}
      {groups.map(([type, list]) => (
        <div key={type} className={`request-group ${type === "Driver" ? "driver" : "vehicle"}`}>
          {typeId == null && <span className="request-type">{t(type)}</span>}
          {list.map(c => (
            <label key={c.id} className="check" title={c.description ?? undefined}>
              <input type="checkbox" disabled={!canWrite || checked == null} checked={checked?.includes(c.id) ?? false}
                onChange={e => setChecked(ids => e.target.checked ? [...(ids ?? []), c.id] : (ids ?? []).filter(x => x !== c.id))} />
              {c.name}
            </label>
          ))}
        </div>
      ))}
    </section>
  );
}

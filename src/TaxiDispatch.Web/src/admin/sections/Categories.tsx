import type { FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { ListPane } from "../ListPane";
import { confirmDelete, FormActions, SelectField, TextAreaField, TextField } from "../fields";
import { can, orNull, useForm, useList, useOne, useWrite } from "../useCrud";
import type { CategoryRequest, CategoryType } from "../types";
import type { Category } from "../../api/types";

import { t } from "../../i18n";
/** Driver and vehicle categories (e.g. "Speaks German", "Station wagon"), used as special requests. */
export function Categories({ sel, go }: SectionProps) {
  const one = useOne<Category>(typeof sel === "number" ? `/api/categories/${sel}` : null);
  const canWrite = can("admin");
  return (
    <Split missing={one.error} hint={t("Categories describe drivers (languages…) and vehicles (station wagon, child seat…). Companies and rides use them as special requests.")}
      list={<ListPane<Category> name="categories" url={() => "/api/categories"}
        // the type shows translated ("Voznik"), so it is searched in the user's language and in English
        localSearch={(c, s) => `${t(c.type)} ${c.type} ${c.name} ${c.description ?? ""}`.toLowerCase().includes(s)}
        row={c => ({ title: c.name, sub: `${t(c.type)}${c.description ? ` · ${c.description}` : ""}` })}
        getId={c => c.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t("New category")} />}>
      {sel === "new" && <CategoryForm key="new" item={null} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
      {typeof sel === "number" && one.data &&
        <CategoryForm key={one.data.id} item={one.data} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
    </Split>
  );
}

function CategoryForm({ item: c, canWrite, onSaved, onDeleted }: {
  item: Category | null; canWrite: boolean; onSaved: (id: number) => void; onDeleted: () => void;
}) {
  const write = useWrite();
  const types = useList<CategoryType>(["categorytypes"], "/api/categorytypes");
  const { values: v, set } = useForm({ typeId: c?.typeId ?? 1 as number | null, name: c?.name ?? "", description: c?.description ?? "" });

  async function submit(e: FormEvent) {
    e.preventDefault();
    const body: CategoryRequest = { typeId: v.typeId ?? 1, name: v.name.trim(), description: orNull(v.description) };
    try {
      if (c) await write.run(`/api/categories/${c.id}`, "PUT", body, t("Category saved"));
      else onSaved((await write.run<Category>("/api/categories", "POST", body, t("Category created"))).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{c ? c.name : t("New category")}</h2></div>
      <div className="form-grid">
        <SelectField label={t("For")} value={v.typeId} onChange={set("typeId")} required disabled={ro}
          options={(types.data?.items ?? []).map(tItem => [tItem.id, t(tItem.type)])} />
        <TextField label={t("Name")} value={v.name} onChange={set("name")} required maxLength={100} disabled={ro} />
        <TextAreaField label={t("Description")} value={v.description} onChange={set("description")} disabled={ro} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!c}
        onDelete={c ? () => confirmDelete(t("category {name}", { name: c.name }))
          && write.run(`/api/categories/${c.id}`, "DELETE", undefined, t("Category deleted")).then(onDeleted, () => {}) : undefined} />
    </form>
  );
}

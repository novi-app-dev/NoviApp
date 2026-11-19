import { useState, type FormEvent } from "react";
import type { AdminDocument } from "./types";
import { useList, useWrite } from "./useCrud";
import { confirmDelete, DateField, SelectField, TextField } from "./fields";
import { useWarnDays } from "../api/hooks";

import { t, locale } from "../i18n";
/** Default warning period; the real one is the DocumentWarnDays setting (Admin → Settings). */
export const DEFAULT_WARN_DAYS = 30;

export function documentState(validUntil: string, warnDays = DEFAULT_WARN_DAYS, now = new Date()): "expired" | "soon" | "ok" {
  const until = new Date(validUntil + "T23:59:59");
  if (until < now) return "expired";
  return until.getTime() - now.getTime() < warnDays * 86400000 ? "soon" : "ok";
}

interface Props {
  baseUrl: string;                  // /api/drivers/12/documents
  types: [string, string][];        // [value, label]
  licenceCategories?: boolean;      // driving licences have categories (B, C, ...)
  canWrite: boolean;
}

/** Documents of a driver or vehicle; old ones stay as history. Expired = red, expiring within the warning days (setting) = amber. */
export function DocumentsTable({ baseUrl, types, licenceCategories, canWrite }: Props) {
  const list = useList<AdminDocument>(["docs"], baseUrl);
  const warnDays = useWarnDays();
  const write = useWrite();
  const [editing, setEditing] = useState<AdminDocument | "new" | null>(null);
  const label = (tItem: string) => types.find(x => x[0] === tItem)?.[1] ?? tItem;
  const docs = [...(list.data?.items ?? [])].sort((a, b) => b.validUntil.localeCompare(a.validUntil));

  return (
    <section className="sub">
      <div className="sub-head">
        <h3>{t("Documents")}</h3>
        {canWrite && !editing && <button onClick={() => setEditing("new")}>{t("+ Add document")}</button>}
      </div>
      {editing && (
        <DocForm key={editing === "new" ? "new" : editing.id} doc={editing === "new" ? null : editing} types={types}
          licenceCategories={licenceCategories} busy={write.busy}
          onCancel={() => setEditing(null)}
          onSave={async body => {
            if (editing === "new") await write.run(baseUrl, "POST", body, t("Document added"));
            else await write.run(`${baseUrl}/${editing.id}`, "PUT", body, t("Document saved"));
            setEditing(null);
          }} />
      )}
      {list.data && docs.length === 0 && <p className="muted small">{t("No documents.")}</p>}
      {docs.length > 0 && (
        <table className="grid">
          <thead><tr><th>{t("Type")}</th><th>{t("Number")}</th>{licenceCategories && <th>{t("Cat.")}</th>}<th>{t("Valid until")}</th><th /></tr></thead>
          <tbody>
            {docs.map(d => {
              const state = documentState(d.validUntil, warnDays);
              return (
                <tr key={d.id} className={state}>
                  <td>{label(d.documentType)}</td>
                  <td>{d.documentNumber}{d.issuedBy ? <span className="muted small"> · {d.issuedBy}</span> : null}</td>
                  {licenceCategories && <td>{d.licenceCategories}</td>}
                  <td>{new Date(d.validUntil).toLocaleDateString(locale())}{state === "expired" ? ` (${t("expired")})` : state === "soon" ? ` (${t("soon")})` : ""}</td>
                  <td className="row-actions">
                    {canWrite && <>
                      <button className="link" onClick={() => setEditing(d)}>{t("Edit")}</button>
                      <button className="link danger" onClick={() => confirmDelete(t("document {number}", { number: d.documentNumber })) &&
                        write.run(`${baseUrl}/${d.id}`, "DELETE", undefined, t("Document deleted"))}>{t("Delete")}</button>
                    </>}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </section>
  );
}

function DocForm({ doc, types, licenceCategories, busy, onSave, onCancel }: {
  doc: AdminDocument | null; types: [string, string][]; licenceCategories?: boolean; busy: boolean;
  onSave: (body: object) => Promise<void>; onCancel: () => void;
}) {
  const [type, setType] = useState<string | null>(doc?.documentType ?? types[0][0]);
  const [number, setNumber] = useState(doc?.documentNumber ?? "");
  const [cats, setCats] = useState(doc?.licenceCategories ?? "");
  const [issuedBy, setIssuedBy] = useState(doc?.issuedBy ?? "");
  const [issuedOn, setIssuedOn] = useState<string | null>(doc?.issuedOn ?? null);
  const [validUntil, setValidUntil] = useState<string | null>(doc?.validUntil ?? null);

  function submit(e: FormEvent) {
    e.preventDefault();
    e.stopPropagation();
    onSave({
      documentType: type, documentNumber: number.trim(), issuedBy: issuedBy.trim() || null, issuedOn, validUntil,
      ...(licenceCategories ? { licenceCategories: cats.trim() || null } : {}),
    }).catch(() => { /* toast shown */ });
  }

  return (
    <form className="dialog form-grid" onSubmit={submit}>
      <SelectField label={t("Type")} value={type} onChange={setType} options={types} required />
      <TextField label={t("Number")} value={number} onChange={setNumber} required maxLength={50} />
      {licenceCategories && type === "DrivingLicence" && <TextField label={t("Licence categories")} value={cats} onChange={setCats} maxLength={50} placeholder="B, C" />}
      <TextField label={t("Issued by")} value={issuedBy} onChange={setIssuedBy} maxLength={100} />
      <DateField label={t("Issued on")} value={issuedOn} onChange={setIssuedOn} />
      <DateField label={t("Valid until")} value={validUntil} onChange={setValidUntil} required />
      <div className="actions wide">
        <button className="primary" disabled={busy}>{doc ? t("Save") : t("Add")}</button>
        <button type="button" onClick={onCancel}>{t("Cancel")}</button>
      </div>
    </form>
  );
}

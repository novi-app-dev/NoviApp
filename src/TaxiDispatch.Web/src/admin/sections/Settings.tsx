import { useEffect, useState, type FormEvent } from "react";
import type { SectionProps } from "../Admin";
import { FormActions, NumberField, SelectField, TextField } from "../fields";
import { can, useOne, useWrite } from "../useCrud";
import { DEFAULT_TAB_ORDER, effectiveTabOrder, fieldLabel, ORDER_FORM_FIELDS } from "../../tabOrder";

import { t } from "../../i18n";
const EXAMPLE = 20;

/** System settings (how this customer wants the system set up): company commission (the default share of ride prices; drivers can have their own % (Drivers → Commission %)) and document warning days. */
export function Settings(_: SectionProps) {
  const current = useOne<{ percent: number }>("/api/settings/commission");
  const write = useWrite();
  const canWrite = can("admin");
  const [percent, setPercent] = useState<number | null>(null);
  useEffect(() => { if (current.data) setPercent(current.data.percent); }, [current.data]);

  function submit(e: FormEvent) {
    e.preventDefault();
    write.run("/api/settings/commission", "PUT", { percent: percent ?? 0 }, t("Commission saved")).catch(() => {});
  }

  const p = percent ?? 0;
  return (
    <div className="detail settings-page">
      <form className="record" onSubmit={submit}>
        <div className="record-head"><h2>{t("Company commission")}</h2></div>
        <p className="muted">
          {t("The company's share of each completed ride's price. It is fixed on the ride when it is completed, so changing it only affects rides completed from now on. A driver with their own Commission % (Drivers) uses that instead.")}
        </p>
        <div className="form-grid">
          <NumberField label={t("Default commission %")} value={percent} onChange={setPercent} min={0} max={100} step={0.5}
            required disabled={!canWrite} />
        </div>
        <p className="estimate">
          {t("Example, a {price} € ride: company {company} €, driver {driver} €", { price: EXAMPLE, company: (EXAMPLE * p / 100).toFixed(2), driver: (EXAMPLE - EXAMPLE * p / 100).toFixed(2) })}
        </p>
        <FormActions canWrite={canWrite} busy={write.busy} isNew={false} />
      </form>
      <DocumentWarnForm />
      <PrebookForm />
      <TabOrderForm />
    </div>
  );
}

/** Days ahead the call center warns about driver / vehicle documents running out. */
function DocumentWarnForm() {
  const current = useOne<{ warnDays: number }>("/api/settings/documents");
  const write = useWrite();
  const canWrite = can("admin");
  const [days, setDays] = useState<number | null>(null);
  useEffect(() => { if (current.data) setDays(current.data.warnDays); }, [current.data]);

  function submit(e: FormEvent) {
    e.preventDefault();
    write.run("/api/settings/documents", "PUT", { warnDays: days ?? 30 }, t("Document warning saved")).catch(() => {});
  }

  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{t("Document warnings")}</h2></div>
      <p className="muted">
        {t("The call center shows a warning for driving licences, taxi permits and vehicle documents that expire within this many days (and for expired ones). Assigning a driver or car with an expired document also shows a warning.")}
      </p>
      <div className="form-grid">
        <NumberField label={t("Warn days ahead")} value={days} onChange={setDays} min={0} max={365} step={1} required disabled={!canWrite} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={false} />
    </form>
  );
}

/** Order form: which fields Tab and Enter visit, and in what order (fields left out are reached with the mouse). */
function TabOrderForm() {
  const current = useOne<{ tabOrder: string[] | null }>("/api/settings/order-form");
  const write = useWrite();
  const canWrite = can("admin");
  const [order, setOrder] = useState<string[]>([]);
  useEffect(() => { if (current.data) setOrder(effectiveTabOrder(current.data.tabOrder)); }, [current.data]);

  const unused = ORDER_FORM_FIELDS.filter(([k]) => !order.includes(k));
  const move = (i: number, d: number) => setOrder(o => {
    const n = [...o];
    [n[i], n[i + d]] = [n[i + d], n[i]];
    return n;
  });
  const isDefault = order.join() === DEFAULT_TAB_ORDER.join();

  function submit(e: FormEvent) {
    e.preventDefault();
    write.run("/api/settings/order-form", "PUT", { tabOrder: isDefault ? null : order }, t("Order form keys saved")).catch(() => {});
  }

  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{t("Order form – Tab and Enter order")}</h2></div>
      <p className="muted">
        {t("The fields the cursor visits with Tab or Enter in the New order form, top to bottom; the form opens on the first one. Fields left out are still there, reached with the mouse. Enter on the Order ride button orders the ride; Shift+Enter in the note starts a new line.")}
      </p>
      <ol className="tab-order">
        {order.map((k, i) => (
          <li key={k}>
            <span>{fieldLabel(k)}</span>
            {canWrite && <>
              <button type="button" disabled={i === 0} onClick={() => move(i, -1)} aria-label={t("Move {field} up", { field: fieldLabel(k) })}>↑</button>
              <button type="button" disabled={i === order.length - 1} onClick={() => move(i, 1)} aria-label={t("Move {field} down", { field: fieldLabel(k) })}>↓</button>
              <button type="button" disabled={order.length === 1} onClick={() => setOrder(o => o.filter(x => x !== k))}
                aria-label={t("Leave out {field}", { field: fieldLabel(k) })}>✕</button>
            </>}
          </li>
        ))}
      </ol>
      {canWrite && (
        <div className="actions wrap">
          {unused.length > 0 && (
            <select aria-label={t("Add a field")} value="" onChange={e => { const k = e.target.value; if (k) setOrder(o => [...o, k]); }}>
              <option value="">{t("+ Add a field…")}</option>
              {unused.map(([k, label]) => <option key={k} value={k}>{label}</option>)}
            </select>
          )}
          <button type="button" disabled={isDefault} onClick={() => setOrder(DEFAULT_TAB_ORDER)}>{t("Every field, as laid out")}</button>
        </div>
      )}
      <FormActions canWrite={canWrite} busy={write.busy} isNew={false} />
    </form>
  );
}

/** Pre-booked rides: the "send ahead" choices in the order form and the preselected one. */
function PrebookForm() {
  const current = useOne<{ options: number[]; defaultMinutes: number }>("/api/settings/prebook");
  const write = useWrite();
  const canWrite = can("admin");
  const [text, setText] = useState("");
  const [def, setDef] = useState<number | null>(null);
  useEffect(() => { if (current.data) { setText(current.data.options.join(", ")); setDef(current.data.defaultMinutes); } }, [current.data]);
  const options = [...new Set(text.split(/[,\s]+/).map(Number).filter(n => Number.isInteger(n) && n > 0))].sort((a, b) => a - b);

  function submit(e: FormEvent) {
    e.preventDefault();
    write.run("/api/settings/prebook", "PUT", { options, defaultMinutes: def }, t("Pre-booking settings saved")).catch(() => {});
  }

  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{t("Pre-booked rides")}</h2></div>
      <p className="muted">{t("A pre-booked ride waits in the Pre-booked list until a car is assigned. It turns red this many minutes before pickup, so the dispatcher knows it is time to send it. The order form offers these choices.")}</p>
      <div className="form-grid">
        <TextField label={t("Choices (minutes)")} value={text} onChange={setText} disabled={!canWrite} hint={t("e.g. 15, 30, 45, 60")} />
        <SelectField<number> label={t("Preselected")} value={def} onChange={setDef} disabled={!canWrite} required
          options={options.map(m => [m, t("{n} min before", { n: m })])} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={false} />
    </form>
  );
}

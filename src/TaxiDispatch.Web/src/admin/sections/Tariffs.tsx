import type { FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { CheckField, confirmDelete, FormActions, NumberField, TextField } from "../fields";
import { can, useForm, useOne, useWrite } from "../useCrud";
import type { AdminTariff, TariffRequest } from "../types";
import { money } from "../../format";

import { AuditHistory } from "../../components/AuditHistory";
import { t } from "../../i18n";
const EXAMPLE_KM = 10;

export function Tariffs({ sel, go }: SectionProps) {
  const one = useOne<AdminTariff>(typeof sel === "number" ? `/api/tariffs/${sel}` : null);
  const canWrite = can("admin");
  return (
    <Split missing={one.error} hint={t("Select a tariff, or add a new one.")}
      list={<ListPane<AdminTariff> name="tariffs" url={() => "/api/tariffs"} localSearch={(tItem, s) => tItem.name.toLowerCase().includes(s)}
        row={tItem => ({
          title: tItem.name,
          sub: `${money(tItem.startFee)} + ${money(tItem.priceKm)}/km · ${t("waiting {price}/h", { price: money(tItem.waitTimeHour) })}`,
          badge: tItem.isDefault ? <Badge kind="ok">{t("default")}</Badge> : null,
        })}
        getId={tItem => tItem.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel={t(t("New tariff"))} />}>
      {sel === "new" && <TariffForm key="new" tariff={null} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
      {typeof sel === "number" && one.data &&
        <>
          <TariffForm key={one.data.id} tariff={one.data} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />
          {can("supervisor") && <AuditHistory entity="tariffs" id={sel} />}
        </>}
    </Split>
  );
}

/** Same formula as Services/PriceCalculator.cs (base, then ± margin, rounded to 0.10). */
function example(v: { startFee: number | null; priceKm: number | null; minDistance: number | null; priceEstimationPercentageMargin: number | null }) {
  const base = (v.startFee ?? 0) + Math.max(EXAMPLE_KM, v.minDistance ?? 0) * (v.priceKm ?? 0);
  const m = (v.priceEstimationPercentageMargin ?? 0) / 100;
  const round = (x: number) => Math.round(x * 10) / 10;
  return { base: round(base), min: round(base * (1 - m)), max: round(base * (1 + m)) };
}

function TariffForm({ tariff: tItem, canWrite, onSaved, onDeleted }: {
  tariff: AdminTariff | null; canWrite: boolean; onSaved: (id: number) => void; onDeleted: () => void;
}) {
  const write = useWrite();
  const { values: v, set } = useForm({
    name: tItem?.name ?? "", startFee: tItem?.startFee ?? null as number | null, priceKm: tItem?.priceKm ?? null as number | null,
    waitTimeHour: tItem?.waitTimeHour ?? null as number | null, minDistance: tItem?.minDistance ?? 0 as number | null,
    priceEstimationPercentageMargin: tItem?.priceEstimationPercentageMargin ?? 0 as number | null, isDefault: tItem?.isDefault ?? false,
  });
  const ex = example(v);

  async function submit(e: FormEvent) {
    e.preventDefault();
    const body: TariffRequest = {
      name: v.name.trim(), startFee: v.startFee ?? 0, priceKm: v.priceKm ?? 0, waitTimeHour: v.waitTimeHour ?? 0,
      minDistance: v.minDistance ?? 0, priceEstimationPercentageMargin: v.priceEstimationPercentageMargin ?? 0, isDefault: v.isDefault,
    };
    try {
      if (tItem) await write.run(`/api/tariffs/${tItem.id}`, "PUT", body, t("Tariff saved"));
      else onSaved((await write.run<AdminTariff>("/api/tariffs", "POST", body, t("Tariff created"))).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{tItem ? tItem.name : t("New tariff")}</h2></div>
      <div className="form-grid">
        <TextField label={t("Name")} value={v.name} onChange={set("name")} required maxLength={100} disabled={ro} />
        <NumberField label={t("Start fee €")} value={v.startFee} onChange={set("startFee")} step={0.01} min={0} required disabled={ro} />
        <NumberField label={t("Price per km €")} value={v.priceKm} onChange={set("priceKm")} step={0.01} min={0} required disabled={ro} />
        <NumberField label={t("Waiting per hour €")} value={v.waitTimeHour} onChange={set("waitTimeHour")} step={0.01} min={0} required disabled={ro} />
        <NumberField label={t("Minimum km charged")} value={v.minDistance} onChange={set("minDistance")} step={0.1} min={0} disabled={ro} />
        <NumberField label={t("Estimate margin %")} value={v.priceEstimationPercentageMargin} onChange={set("priceEstimationPercentageMargin")}
          step={1} min={0} max={100} disabled={ro} hint={t("Price range shown to the caller: ± this %")} />
        <CheckField label={t("Default tariff (when the company has none)")} checked={v.isDefault} onChange={set("isDefault")} disabled={ro} />
      </div>
      <p className="estimate">
        {t("Example, {km} km:", { km: EXAMPLE_KM })} <b>{money(ex.base)}</b>{ex.min !== ex.max && <> · {t("estimate shown {min} – {max}", { min: money(ex.min), max: money(ex.max) })}</>}
      </p>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!tItem}
        onDelete={tItem ? () => confirmDelete(t("tariff {name}", { name: tItem.name }))
          && write.run(`/api/tariffs/${tItem.id}`, "DELETE", undefined, t("Tariff deleted")).then(onDeleted, () => {}) : undefined} />
    </form>
  );
}

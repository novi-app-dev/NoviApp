import type { FormEvent } from "react";
import { Split, type SectionProps } from "../Admin";
import { Badge, ListPane } from "../ListPane";
import { CheckField, confirmDelete, FormActions, NumberField, TextField } from "../fields";
import { can, useForm, useOne, useWrite } from "../useCrud";
import type { AdminTariff, TariffRequest } from "../types";
import { money } from "../../format";

const EXAMPLE_KM = 10;

export function Tariffs({ sel, go }: SectionProps) {
  const one = useOne<AdminTariff>(typeof sel === "number" ? `/api/tariffs/${sel}` : null);
  const canWrite = can("admin");
  return (
    <Split missing={one.error} hint="Select a tariff, or add a new one."
      list={<ListPane<AdminTariff> name="tariffs" url={() => "/api/tariffs"} localSearch={(t, s) => t.name.toLowerCase().includes(s)}
        row={t => ({
          title: t.name,
          sub: `${money(t.startFee)} + ${money(t.priceKm)}/km · waiting ${money(t.waitTimeHour)}/h`,
          badge: t.isDefault ? <Badge kind="ok">default</Badge> : null,
        })}
        getId={t => t.id} selectedId={typeof sel === "number" ? sel : null} onSelect={go}
        onNew={canWrite ? () => go("new") : undefined} newLabel="New tariff" />}>
      {sel === "new" && <TariffForm key="new" tariff={null} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
      {typeof sel === "number" && one.data &&
        <TariffForm key={one.data.id} tariff={one.data} canWrite={canWrite} onSaved={go} onDeleted={() => go(null)} />}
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

function TariffForm({ tariff: t, canWrite, onSaved, onDeleted }: {
  tariff: AdminTariff | null; canWrite: boolean; onSaved: (id: number) => void; onDeleted: () => void;
}) {
  const write = useWrite();
  const { values: v, set } = useForm({
    name: t?.name ?? "", startFee: t?.startFee ?? null as number | null, priceKm: t?.priceKm ?? null as number | null,
    waitTimeHour: t?.waitTimeHour ?? null as number | null, minDistance: t?.minDistance ?? 0 as number | null,
    priceEstimationPercentageMargin: t?.priceEstimationPercentageMargin ?? 0 as number | null, isDefault: t?.isDefault ?? false,
  });
  const ex = example(v);

  async function submit(e: FormEvent) {
    e.preventDefault();
    const body: TariffRequest = {
      name: v.name.trim(), startFee: v.startFee ?? 0, priceKm: v.priceKm ?? 0, waitTimeHour: v.waitTimeHour ?? 0,
      minDistance: v.minDistance ?? 0, priceEstimationPercentageMargin: v.priceEstimationPercentageMargin ?? 0, isDefault: v.isDefault,
    };
    try {
      if (t) await write.run(`/api/tariffs/${t.id}`, "PUT", body, "Tariff saved");
      else onSaved((await write.run<AdminTariff>("/api/tariffs", "POST", body, "Tariff created")).id);
    } catch { /* toast shown */ }
  }

  const ro = !canWrite;
  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{t ? t.name : "New tariff"}</h2></div>
      <div className="form-grid">
        <TextField label="Name" value={v.name} onChange={set("name")} required maxLength={100} disabled={ro} />
        <NumberField label="Start fee €" value={v.startFee} onChange={set("startFee")} step={0.01} min={0} required disabled={ro} />
        <NumberField label="Price per km €" value={v.priceKm} onChange={set("priceKm")} step={0.01} min={0} required disabled={ro} />
        <NumberField label="Waiting per hour €" value={v.waitTimeHour} onChange={set("waitTimeHour")} step={0.01} min={0} required disabled={ro} />
        <NumberField label="Minimum km charged" value={v.minDistance} onChange={set("minDistance")} step={0.1} min={0} disabled={ro} />
        <NumberField label="Estimate margin %" value={v.priceEstimationPercentageMargin} onChange={set("priceEstimationPercentageMargin")}
          step={1} min={0} max={100} disabled={ro} hint="Price range shown to the caller: ± this %" />
        <CheckField label="Default tariff (when the company has none)" checked={v.isDefault} onChange={set("isDefault")} disabled={ro} />
      </div>
      <p className="estimate">
        Example, {EXAMPLE_KM} km: <b>{money(ex.base)}</b>{ex.min !== ex.max && <> · estimate shown {money(ex.min)} – {money(ex.max)}</>}
      </p>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={!t}
        onDelete={t ? () => confirmDelete(`tariff ${t.name}`)
          && write.run(`/api/tariffs/${t.id}`, "DELETE", undefined, "Tariff deleted").then(onDeleted, () => {}) : undefined} />
    </form>
  );
}

import { useEffect, useState, type FormEvent } from "react";
import type { SectionProps } from "../Admin";
import { FormActions, NumberField } from "../fields";
import { can, useOne, useWrite } from "../useCrud";

const EXAMPLE = 20;

/** Settings: company commission (the default share of ride prices; drivers can have their own % (Drivers → Commission %)) and document warning days. */
export function Settings(_: SectionProps) {
  const current = useOne<{ percent: number }>("/api/settings/commission");
  const write = useWrite();
  const canWrite = can("admin");
  const [percent, setPercent] = useState<number | null>(null);
  useEffect(() => { if (current.data) setPercent(current.data.percent); }, [current.data]);

  function submit(e: FormEvent) {
    e.preventDefault();
    write.run("/api/settings/commission", "PUT", { percent: percent ?? 0 }, "Commission saved").catch(() => {});
  }

  const p = percent ?? 0;
  return (
    <div className="detail settings-page">
      <form className="record" onSubmit={submit}>
        <div className="record-head"><h2>Company commission</h2></div>
        <p className="muted">
          The company's share of each completed ride's price. It is fixed on the ride when it is completed, so changing it
          only affects rides completed from now on. A driver with their own <b>Commission %</b> (Drivers) uses that instead.
        </p>
        <div className="form-grid">
          <NumberField label="Default commission %" value={percent} onChange={setPercent} min={0} max={100} step={0.5}
            required disabled={!canWrite} />
        </div>
        <p className="estimate">
          Example, a {EXAMPLE} € ride: company {(EXAMPLE * p / 100).toFixed(2)} €, driver {(EXAMPLE - EXAMPLE * p / 100).toFixed(2)} €
        </p>
        <FormActions canWrite={canWrite} busy={write.busy} isNew={false} />
      </form>
      <DocumentWarnForm />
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
    write.run("/api/settings/documents", "PUT", { warnDays: days ?? 30 }, "Document warning saved").catch(() => {});
  }

  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>Document warnings</h2></div>
      <p className="muted">
        The call center shows a warning for driving licences, taxi permits and vehicle documents that expire within this
        many days (and for expired ones). Assigning a driver or car with an expired document also shows a warning.
      </p>
      <div className="form-grid">
        <NumberField label="Warn days ahead" value={days} onChange={setDays} min={0} max={365} step={1} required disabled={!canWrite} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={false} />
    </form>
  );
}

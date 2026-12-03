import { useEffect, useRef, useState, type FormEvent } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import type { SectionProps } from "../Admin";
import { FormActions, NumberField, TextAreaField, TextField } from "../fields";
import { can, useOne, useWrite } from "../useCrud";
import { fetchBlob, uploadFile } from "../../api/client";
import { useToast } from "../../components/Toast";
import { AuditHistory } from "../../components/AuditHistory";
import { t } from "../../i18n";

interface Settings {
  issuerName: string | null; address: string | null; postCity: string | null; taxId: string | null; vatId: string | null;
  registrationNumber: string | null; iban: string | null; bank: string | null; swift: string | null; phone: string | null;
  email: string | null; web: string | null; footerText: string | null; vatPercent: number; numberPrefix: string; dueDays: number;
  hasLogo: boolean;
}

type Text = Exclude<keyof Settings, "vatPercent" | "dueDays" | "hasLogo">;
const empty: Settings = {
  issuerName: "", address: "", postCity: "", taxId: "", vatId: "", registrationNumber: "", iban: "", bank: "", swift: "",
  phone: "", email: "", web: "", footerText: "", vatPercent: 9.5, numberPrefix: "", dueDays: 15, hasLogo: false,
};

/**
 * Invoice header / footer (issuer data, logo, footer text) and rules (VAT % included in ride prices, number prefix,
 * days to pay). Copied into each invoice when it is issued; changes apply to invoices issued from now on.
 */
export function InvoiceSettings(_: SectionProps) {
  const current = useOne<Settings>("/api/invoices/settings");
  const write = useWrite();
  const canWrite = can("admin");
  const [v, setV] = useState<Settings>(empty);
  useEffect(() => { if (current.data) setV(current.data); }, [current.data]);
  const set = (k: Text) => (value: string) => setV(s => ({ ...s, [k]: value }));

  function submit(e: FormEvent) {
    e.preventDefault();
    const { hasLogo: _h, ...body } = v;
    write.run("/api/invoices/settings", "PUT", body, t("Invoice settings saved")).catch(() => {});
  }

  const ro = !canWrite;
  const year = new Date().getFullYear();
  return (
    <div className="detail settings-page">
      <form className="record" onSubmit={submit}>
        <div className="record-head"><h2>{t("Invoice header and footer")}</h2></div>
        <p className="muted">{t("Printed on every invoice. Each invoice keeps the data it was issued with; changes apply to invoices issued from now on.")}</p>
        <div className="form-grid">
          <TextField label={t("Company name")} value={v.issuerName} onChange={set("issuerName")} required maxLength={200} disabled={ro} />
          <TextField label={t("Address")} value={v.address} onChange={set("address")} maxLength={200} disabled={ro} />
          <TextField label={t("Post code and town")} value={v.postCity} onChange={set("postCity")} maxLength={100} disabled={ro} placeholder="1000 Ljubljana" />
          <TextField label={t("Tax number")} value={v.taxId} onChange={set("taxId")} maxLength={40} disabled={ro} />
          <TextField label={t("VAT ID")} value={v.vatId} onChange={set("vatId")} maxLength={40} disabled={ro} placeholder="SI12345678" />
          <TextField label={t("Registration number")} value={v.registrationNumber} onChange={set("registrationNumber")} maxLength={40} disabled={ro} />
          <TextField label="IBAN" value={v.iban} onChange={set("iban")} maxLength={40} disabled={ro} />
          <TextField label={t("Bank")} value={v.bank} onChange={set("bank")} maxLength={200} disabled={ro} />
          <TextField label="BIC / SWIFT" value={v.swift} onChange={set("swift")} maxLength={40} disabled={ro} />
          <TextField label={t("Phone")} value={v.phone} onChange={set("phone")} maxLength={40} disabled={ro} />
          <TextField label={t("Email")} value={v.email} onChange={set("email")} maxLength={100} disabled={ro} />
          <TextField label={t("Web")} value={v.web} onChange={set("web")} maxLength={100} disabled={ro} />
          <TextAreaField label={t("Footer text")} value={v.footerText} onChange={set("footerText")} rows={2} disabled={ro}
            hint={t("e.g. court register entry, share capital, thank-you note")} />
        </div>
        <div className="record-head"><h2>{t("Invoice rules")}</h2></div>
        <div className="form-grid">
          <NumberField label={t("VAT % included in ride prices")} value={v.vatPercent} onChange={n => setV(s => ({ ...s, vatPercent: n ?? 0 }))}
            min={0} max={50} step={0.1} required disabled={ro} hint={t("A taxable company with its own tax rate uses that rate instead")} />
          <TextField label={t("Invoice number prefix")} value={v.numberPrefix} onChange={set("numberPrefix")} maxLength={10} disabled={ro}
            hint={t("Example: {number}", { number: `${v.numberPrefix ?? ""}${year}-00001` })} />
          <NumberField label={t("Days to pay (companies paying monthly)")} value={v.dueDays} onChange={n => setV(s => ({ ...s, dueDays: n ?? 0 }))}
            min={0} max={365} step={1} required disabled={ro} />
        </div>
        <FormActions canWrite={canWrite} busy={write.busy} isNew={false} />
      </form>
      <LogoForm hasLogo={current.data?.hasLogo ?? false} canWrite={canWrite} />
      {can("supervisor") && <AuditHistory entity="settings" />}
    </div>
  );
}

/** Logo in the invoice header (PNG / JPEG ≤ 500 KB), loaded with the token. */
function LogoForm({ hasLogo, canWrite }: { hasLogo: boolean; canWrite: boolean }) {
  const url = "/api/invoices/settings/logo";
  const qc = useQueryClient();
  const toast = useToast();
  const write = useWrite();
  const input = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const logo = useQuery({ queryKey: ["invoice-logo", hasLogo], queryFn: () => fetchBlob(url), enabled: hasLogo, staleTime: Infinity });
  const [src, setSrc] = useState<string | null>(null);
  useEffect(() => {
    if (!hasLogo || !logo.data) { setSrc(null); return; }
    const u = URL.createObjectURL(logo.data);
    setSrc(u);
    return () => URL.revokeObjectURL(u);
  }, [logo.data, hasLogo]);

  async function pick(file: File | undefined) {
    if (!file) return;
    if (file.size > 500 * 1024 || !/^image\/(jpeg|png)$/.test(file.type)) {
      toast(t("The logo must be a PNG or JPEG of at most 500 KB"), "error");
      return;
    }
    setBusy(true);
    try {
      await uploadFile(url, file);
      toast(t("Logo saved"), "success");
      await qc.invalidateQueries();
    } catch (e) {
      toast((e as Error).message, "error");
    } finally {
      setBusy(false);
      if (input.current) input.current.value = "";
    }
  }

  return (
    <section className="record">
      <div className="record-head"><h2>{t("Logo")}</h2></div>
      <div className="invoice-logo">
        <div className="invoice-logo-box">{src ? <img src={src} alt={t("Logo")} /> : <span className="muted">{t("No logo: the company name is printed instead")}</span>}</div>
        {canWrite && (
          <div className="driver-photo-actions">
            <input ref={input} type="file" accept="image/png,image/jpeg" hidden onChange={e => pick(e.target.files?.[0])} />
            <button type="button" disabled={busy} onClick={() => input.current?.click()}>{hasLogo ? t("Replace logo") : t("Upload logo")}</button>
            {hasLogo && <button type="button" className="danger" disabled={busy || write.busy}
              onClick={() => write.run(url, "DELETE", undefined, t("Logo removed")).catch(() => {})}>{t("Remove")}</button>}
          </div>
        )}
      </div>
    </section>
  );
}

import { useEffect, useRef, useState, type FormEvent } from "react";
import type { SectionProps } from "../Admin";
import { FormActions, TextField } from "../fields";
import { can, useOne, useWrite } from "../useCrud";
import { api, uploadFile } from "../../api/client";
import { AuditHistory } from "../../components/AuditHistory";
import { useBrand } from "../../components/Brand";
import { useToast } from "../../components/Toast";
import { t } from "../../i18n";
import { logoSrc, refreshBranding, themeOptions, type Theme } from "../../theme";

/** Colours of each theme's sample card (the real values are in styles.css). */
const SWATCH: Record<Theme, { bg: string; panel: string; text: string; primary: string; primaryText: string; header: string }> = {
  light: { bg: "#eef0f3", panel: "#ffffff", text: "#1d2330", primary: "#2563eb", primaryText: "#fff", header: "#ffffff" },
  dark: { bg: "#0f1520", panel: "#1a2230", text: "#e6e9ef", primary: "#4f8cff", primaryText: "#fff", header: "#1a2230" },
  taxi: { bg: "#f4f1e8", panel: "#ffffff", text: "#17181c", primary: "#ffc72c", primaryText: "#17181c", header: "#17181c" },
  contrast: { bg: "#ffffff", panel: "#ffffff", text: "#000000", primary: "#0033cc", primaryText: "#fff", header: "#ffffff" },
};

/** Admin "Appearance" (user's choices): the installation's default colour theme and its own logo. */
export function Appearance(_: SectionProps) {
  return (
    <div className="detail settings-page">
      <NameForm />
      <ThemeForm />
      <LogoForm />
      {can("supervisor") && <AuditHistory entity="settings" />}
    </div>
  );
}

interface BrandingDto { defaultTheme: Theme; themes: Theme[]; hasLogo: boolean; logoVersion: string; name: string; hasDarkLogo: boolean }

function NameForm() {
  const current = useOne<BrandingDto>("/api/branding");
  const write = useWrite();
  const canWrite = can("admin");
  const [name, setName] = useState("");
  useEffect(() => { if (current.data) setName(current.data.name); }, [current.data]);

  async function submit(e: FormEvent) {
    e.preventDefault();
    await write.run("/api/branding/name", "PUT", { name }, t("Name saved")).catch(() => {});
    await refreshBranding();
  }

  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{t("Name")}</h2></div>
      <div className="fields">
        <TextField label={t("Name in the header and the browser tab")} value={name} onChange={setName} maxLength={40}
          disabled={!canWrite} placeholder="TaxiDispatch" hint={t("Empty = TaxiDispatch")} />
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={false} />
    </form>
  );
}

function ThemeForm() {
  const current = useOne<BrandingDto>("/api/branding");
  const write = useWrite();
  const canWrite = can("admin");
  const [theme, setTheme] = useState<Theme>("light");
  useEffect(() => { if (current.data) setTheme(current.data.defaultTheme); }, [current.data]);

  async function submit(e: FormEvent) {
    e.preventDefault();
    await write.run("/api/branding/theme", "PUT", { theme }, t("Default theme saved")).catch(() => {});
    await refreshBranding();
  }

  return (
    <form className="record" onSubmit={submit}>
      <div className="record-head"><h2>{t("Colour theme")}</h2></div>
      <p className="muted">{t("The look of every screen for users who have not picked their own. Each user can choose another theme in the header of their screen.")}</p>
      <div className="theme-cards" role="radiogroup" aria-label={t("Colour theme")}>
        {themeOptions().map(([key, label]) => {
          const c = SWATCH[key];
          return (
            <label key={key} className={`theme-card${theme === key ? " on" : ""}`}>
              <input type="radio" name="theme" value={key} checked={theme === key} disabled={!canWrite} onChange={() => setTheme(key)} />
              <span className="theme-sample" style={{ background: c.bg, color: c.text }}>
                <span className="theme-sample-head" style={{ background: c.header, borderBottomColor: key === "taxi" ? c.primary : "transparent" }} />
                <span className="theme-sample-panel" style={{ background: c.panel, borderColor: key === "contrast" ? "#000" : "transparent" }}>
                  <span style={{ color: c.text }}>Aa</span>
                  <span className="theme-sample-btn" style={{ background: c.primary, color: c.primaryText }}>OK</span>
                </span>
              </span>
              <span className="theme-name">{label}</span>
            </label>
          );
        })}
      </div>
      <FormActions canWrite={canWrite} busy={write.busy} isNew={false} />
    </form>
  );
}

function LogoForm() {
  useBrand();
  const toast = useToast();
  const current = useOne<BrandingDto>("/api/branding");
  const canWrite = can("admin");
  const [busy, setBusy] = useState(false);

  async function run(work: () => Promise<unknown>, done: string) {
    setBusy(true);
    try {
      await work();
      await refreshBranding();
      await current.refetch();
      toast(done, "success");
    } catch (e) {
      toast((e as Error).message, "error");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="record">
      <div className="record-head"><h2>{t("Logo")}</h2></div>
      <p className="muted">{t("Shown in the header of every screen, on the login form, in the browser tab, in the partner portal, in the driver app and on the customer pages. PNG, JPEG or WebP, at most 500 KB; a wide logo on a transparent background works best.")}</p>
      <div className="logo-preview">
        <div className="logo-box light"><img src={logoSrc(false)} alt={t("Logo")} /></div>
        <span className="muted small">{current.data?.hasLogo ? t("Your own logo") : t("Built-in logo")}</span>
      </div>
      {canWrite && (
        <LogoButtons busy={busy} upload={t("Upload a logo…")}
          onFile={f => void run(() => uploadFile("/api/branding/logo", f), t("Logo saved"))}
          remove={current.data?.hasLogo ? t("Use the built-in logo") : undefined}
          onRemove={() => void run(() => api("/api/branding/logo", { method: "DELETE" }), t("Back to the built-in logo"))} />
      )}
      <h3>{t("Logo for dark backgrounds")}</h3>
      <p className="muted">{t("Used in the dark theme and in the black header of the taxi theme, e.g. a light version of the logo. Without it the logo above is shown there too.")}</p>
      <div className="logo-preview">
        <div className="logo-box dark"><img src={logoSrc(true)} alt={t("Logo for dark backgrounds")} /></div>
        <span className="muted small">{current.data?.hasDarkLogo ? t("Your own logo") : t("Same as the logo above")}</span>
      </div>
      {canWrite && (
        <LogoButtons busy={busy} upload={t("Upload a logo for dark backgrounds…")}
          onFile={f => void run(() => uploadFile("/api/branding/logo/dark", f), t("Logo saved"))}
          remove={current.data?.hasDarkLogo ? t("Remove the dark-background logo") : undefined}
          onRemove={() => void run(() => api("/api/branding/logo/dark", { method: "DELETE" }), t("Logo removed"))} />
      )}
    </div>
  );
}

function LogoButtons({ busy, upload, onFile, remove, onRemove }: {
  busy: boolean; upload: string; onFile: (f: File) => void; remove?: string; onRemove: () => void;
}) {
  const input = useRef<HTMLInputElement>(null);
  return (
    <div className="row" style={{ gap: 8, alignItems: "center" }}>
      <button type="button" className="primary" disabled={busy} onClick={() => input.current?.click()}>{upload}</button>
      <input ref={input} type="file" accept="image/png,image/jpeg,image/webp" hidden
        onChange={e => {
          const f = e.target.files?.[0];
          e.target.value = "";
          if (f) onFile(f);
        }} />
      {remove && <button type="button" disabled={busy} onClick={onRemove}>{remove}</button>}
    </div>
  );
}

import { useSyncExternalStore } from "react";
import { t } from "../i18n";
import { appName, hasOwnLogo, logoUrl, onThemeChange } from "../theme";

let version = 0;
onThemeChange(() => { version++; });

/** Re-renders the caller when the theme or the logo changes (admin upload, the other window, the account's choice). */
export function useBrand() {
  return useSyncExternalStore(onThemeChange, () => version);
}

/**
 * Logo at the left of every header (user's rule): an uploaded logo stands alone (it already carries the name); the
 * built-in one gets the installation's name next to it. `section` = a page name after it (admin: "Admin").
 */
export function Brand({ section }: { section?: string }) {
  useBrand();
  const own = hasOwnLogo();
  const text = own ? section : section ? t("{name} · {section}", { name: appName(), section }) : appName();
  return (
    <div className={`brand${own ? " own" : ""}`}>
      <img src={logoUrl("header")} alt={own ? appName() : ""} />
      {text && <h1>{text}</h1>}
    </div>
  );
}

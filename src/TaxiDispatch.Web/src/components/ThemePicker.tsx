import type { CSSProperties } from "react";
import { api, auth } from "../api/client";
import { t } from "../i18n";
import { defaultTheme, rememberUserTheme, themeOptions, userTheme, type Theme } from "../theme";
import { useBrand } from "./Brand";

/**
 * Header drop-down: the logged-in user's colour theme, saved on their account (user's choice). "Default" follows the
 * installation's theme from admin Appearance. Changes at once, the other window follows.
 */
export function ThemePicker({ style }: { style?: CSSProperties }) {
  useBrand(); // re-render when the default changes
  const own = userTheme();
  const options = themeOptions();
  const defaultName = options.find(([k]) => k === defaultTheme())?.[1] ?? "";
  async function choose(value: string) {
    const theme = value === "" ? null : value as Theme;
    rememberUserTheme(theme);
    if (auth.token) await api("/api/auth/theme", { method: "PUT", body: { theme } }).catch(() => {});
  }
  return (
    <select className="theme-picker" value={own ?? ""} onChange={e => void choose(e.target.value)}
      aria-label={t("Theme")} title={t("Theme")} style={style}>
      <option value="">{t("Default ({name})", { name: defaultName })}</option>
      {options.map(([k, label]) => <option key={k} value={k}>{label}</option>)}
    </select>
  );
}

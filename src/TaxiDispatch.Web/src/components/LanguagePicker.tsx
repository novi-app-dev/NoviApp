import type { CSSProperties } from "react";
import { api, auth } from "../api/client";
import { currentLang, LANGUAGES, rememberLanguage, t, type Lang } from "../i18n";

/** Header drop-down: the logged-in user's language, saved on their account; the screen reloads in it. */
export function LanguagePicker({ style }: { style?: CSSProperties }) {
  async function choose(lang: Lang) {
    if (auth.token) await api("/api/auth/language", { method: "PUT", body: { language: lang } }).catch(() => {});
    rememberLanguage(lang);
  }
  return (
    <select className="lang-picker" value={currentLang()} onChange={e => void choose(e.target.value as Lang)}
      aria-label={t("Language")} title={t("Language")} style={style}>
      {LANGUAGES.map(([code, name]) => <option key={code} value={code}>{name}</option>)}
    </select>
  );
}

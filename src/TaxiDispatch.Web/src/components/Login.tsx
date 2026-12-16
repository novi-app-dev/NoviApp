import { useState, type FormEvent } from "react";
import { api, ApiError, auth } from "../api/client";
import { can } from "../admin/useCrud";
import { DASHBOARD_PATH, isAdminWindow, isDashboardWindow, isMapWindow } from "../sync";

import { currentLang, rememberLanguage, t, type Lang } from "../i18n";
import { logoUrl, rememberUserTheme, appName, hasOwnLogo } from "../theme";
import { useBrand } from "./Brand";
export function Login() {
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  useBrand();

  async function submit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError("");
    try {
      const res = await api<{ token: string; user: { language: string; theme?: string | null } }>("/api/auth/login", { method: "POST", body: { username, password }, anonymous: true });
      auth.set(res.token);
      rememberUserTheme(res.user.theme);
      const lang = res.user.language as Lang;
      if (lang !== currentLang()) {
        rememberLanguage(lang, false);
        if (!(can("supervisor") && !isMapWindow() && !isAdminWindow() && !isDashboardWindow())) { location.reload(); return; }
      }
      // admins and supervisors start on the dashboard (only when logging in on the call center page)
      if (can("supervisor") && !isMapWindow() && !isAdminWindow() && !isDashboardWindow()) location.assign(DASHBOARD_PATH);
    } catch (err) {
      // the API sends the reason in the user's language (wrong password, account locked for n minutes)
      setError(err instanceof ApiError && err.status === 0 ? t("API not reachable") : (err as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="login">
      <form onSubmit={submit}>
        <img className="brand-logo" src={logoUrl("page")} alt="" />
        {!hasOwnLogo("page") && <h1>{appName()}</h1>}
        <label>{t("Username")}<input value={username} onChange={e => setUsername(e.target.value)} autoComplete="username" autoFocus required /></label>
        <label>{t("Password")}<input type="password" value={password} onChange={e => setPassword(e.target.value)} autoComplete="current-password" required /></label>
        <p className="error" role="alert">{error}</p>
        <button className="primary" disabled={busy}>{busy ? t("Logging in…") : t("Log in")}</button>
      </form>
    </div>
  );
}

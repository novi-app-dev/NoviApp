import { useState, type FormEvent } from "react";
import { api, ApiError, auth } from "../api/client";
import { can } from "../admin/useCrud";
import { DASHBOARD_PATH, isAdminWindow, isDashboardWindow, isMapWindow } from "../sync";

export function Login() {
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);

  async function submit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError("");
    try {
      const res = await api<{ token: string }>("/api/auth/login", { method: "POST", body: { username, password }, anonymous: true });
      auth.set(res.token);
      // admins and supervisors start on the dashboard (only when logging in on the call center page)
      if (can("supervisor") && !isMapWindow() && !isAdminWindow() && !isDashboardWindow()) location.assign(DASHBOARD_PATH);
    } catch (err) {
      setError(err instanceof ApiError && err.status === 401 ? "Wrong username or password" : (err as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="login">
      <form onSubmit={submit}>
        <h1>TaxiDispatch</h1>
        <label>Username<input value={username} onChange={e => setUsername(e.target.value)} autoComplete="username" autoFocus required /></label>
        <label>Password<input type="password" value={password} onChange={e => setPassword(e.target.value)} autoComplete="current-password" required /></label>
        <p className="error" role="alert">{error}</p>
        <button className="primary" disabled={busy}>{busy ? "Logging in…" : "Log in"}</button>
      </form>
    </div>
  );
}

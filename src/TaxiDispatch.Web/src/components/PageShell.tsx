import type { ReactNode } from "react";
import { auth } from "../api/client";
import { TopNav } from "./TopNav";

/** Header with the screen menu and a scrolling main area, for the pages next to the call center (rides, statements). */
export function PageShell({ children }: { children: ReactNode }) {
  const user = auth.user();
  return (
    <div className="dashboard">
      <header className="top">
        <h1>TaxiDispatch</h1>
        <TopNav />
        <span className="user" style={{ marginLeft: "auto" }}>{user?.name}</span>
        <button onClick={() => auth.set(null)}>Log out</button>
      </header>
      <main className="dash-main">{children}</main>
    </div>
  );
}

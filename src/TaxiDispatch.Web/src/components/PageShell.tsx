import type { ReactNode } from "react";
import { auth } from "../api/client";
import { TopNav } from "./TopNav";

import { t } from "../i18n";
import { LanguagePicker } from "./LanguagePicker";
import { ThemePicker } from "./ThemePicker";
import { Brand } from "./Brand";
/** Header with the screen menu and a scrolling main area, for the pages next to the call center (rides, statements). */
export function PageShell({ children }: { children: ReactNode }) {
  const user = auth.user();
  return (
    <div className="dashboard">
      <header className="top">
        <Brand />
        <TopNav />
        <LanguagePicker style={{ marginLeft: "auto" }} />
        <ThemePicker />
        <span className="user">{user?.name}</span>
        <button onClick={() => void auth.logout()}>{t("Log out")}</button>
      </header>
      <main className="dash-main">{children}</main>
    </div>
  );
}

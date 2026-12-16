import type { ReactNode } from "react";
import { auth } from "../api/client";
import { LanguagePicker } from "./LanguagePicker";
import { ThemePicker } from "./ThemePicker";
import { Brand } from "./Brand";
import { MessagesButton } from "./Messages";
import { useLiveConnected } from "../api/live";
import type { UnitsResponse } from "../api/types";
import { time, UNIT_STATUSES } from "../format";

import { t } from "../i18n";
interface Props {
  units: UnitsResponse | undefined;
  onNewOrder?: () => void; // call center window only
  children?: ReactNode;    // window-specific buttons / status
}

export function Header({ units, onNewOrder, children }: Props) {
  const user = auth.user();
  const live = useLiveConnected();
  const counts: Record<string, number> = {};
  for (const u of units?.units ?? []) counts[u.statusName] = (counts[u.statusName] ?? 0) + 1;

  let feed = "…";
  if (units) feed = units.feedOk ? t("Cars {time}", { time: time(units.fetchedAt) })
    : units.fetchedAt ? t("Car feed down since {time}", { time: time(units.failingSince) }) : t("Car feed not available");

  return (
    <header className="top">
      <Brand />
      {onNewOrder && <button className="primary" onClick={onNewOrder} title="F2">{t("+ New order")}{" "}<kbd>F2</kbd></button>}
      {children}
      <MessagesButton />
      <div className="counts">
        {UNIT_STATUSES.filter(([s]) => s !== "unknown" || counts[s]).map(([s, label]) => (
          <span key={s} title={label}><i className={`dot ${s}`} />{label} <b>{counts[s] ?? 0}</b></span>
        ))}
      </div>
      <span className={`feed${units && !units.feedOk ? " down" : ""}`}>{feed}</span>
      <span className={`live${live ? " on" : ""}`} title={live ? t("Live updates connected") : t("Live updates down: refreshing every 5 s")}>
        <i className="dot" />{live ? t("Live") : t("Polling")}
      </span>
      <LanguagePicker />
      <ThemePicker />
      <span className="user">{user?.name}</span>
      <button onClick={() => void auth.logout()}>{t("Log out")}</button>
    </header>
  );
}

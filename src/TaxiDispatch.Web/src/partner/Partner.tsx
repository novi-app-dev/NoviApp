import { useState } from "react";
import { auth } from "../api/client";
import { LanguagePicker } from "../components/LanguagePicker";
import { ThemePicker } from "../components/ThemePicker";
import { Brand } from "../components/Brand";
import { t } from "../i18n";
import { usePartnerMe } from "./api";
import { PartnerRides } from "./PartnerRides";
import { PartnerDrivers, PartnerMap, PartnerVehicles } from "./PartnerFleet";
import { PartnerStatements } from "./PartnerStatements";

type Tab = "rides" | "map" | "drivers" | "vehicles" | "invoices";

/**
 * Partner portal (/dispatch/partner). External partner (hotel…): its company's rides, order / edit / cancel.
 * Internal partner (driver firm): its cars on the map, drivers, vehicles, and rides when the admin allowed it.
 */
export function Partner() {
  const me = usePartnerMe();
  const user = auth.user();
  const internal = me.data?.companyType === "Internal";
  const tabs: [Tab, string][] = me.data == null ? [] : internal
    ? [["map", t("Map")], ["drivers", t("Drivers")], ["vehicles", t("Vehicles")], ...(me.data.canSeeRides ? [["rides", t("Rides")] as [Tab, string]] : [])]
    : [["rides", t("Rides")], ["invoices", t("Invoices")]];
  const [chosen, setTab] = useState<Tab | null>(null);
  const tab = chosen && tabs.some(([k]) => k === chosen) ? chosen : tabs[0]?.[0];

  return (
    <div className="dashboard partner">
      <header className="top">
        <Brand />
        {me.data && <span className="partner-company">{me.data.company}</span>}
        {tabs.length > 1 && (
          <nav className="presets" aria-label={t("Menu")}>
            {tabs.map(([k, label]) => <button key={k} className={tab === k ? "active" : ""} onClick={() => setTab(k)}>{label}</button>)}
          </nav>
        )}
        <LanguagePicker style={{ marginLeft: "auto" }} />
        <ThemePicker />
        <span className="user">{user?.name}</span>
        <button onClick={() => void auth.logout()}>{t("Log out")}</button>
      </header>
      <main className={`dash-main${tab === "map" ? " partner-map-main" : ""}`}>
        {me.isLoading && <p className="muted">{t("Loading…")}</p>}
        {me.error && <p className="error">{(me.error as Error).message}</p>}
        {me.data && tab === "rides" && <PartnerRides me={me.data} />}
        {me.data && tab === "map" && <PartnerMap canSeeRides={me.data.canSeeRides} />}
        {me.data && tab === "drivers" && <PartnerDrivers />}
        {me.data && tab === "vehicles" && <PartnerVehicles />}
        {me.data && tab === "invoices" && <PartnerStatements />}
      </main>
    </div>
  );
}

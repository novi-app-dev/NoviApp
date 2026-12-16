import { Children, useCallback, useEffect, useState, type ComponentType, type ReactNode } from "react";
import { ApiError, auth } from "../api/client";
import { can, type Level } from "./useCrud";
import { TopNav } from "../components/TopNav";
import { Settings } from "./sections/Settings";
import { InvoiceSettings } from "./sections/InvoiceSettings";
import { DriverApp } from "./sections/DriverApp";
import { Drivers } from "./sections/Drivers";
import { Vehicles } from "./sections/Vehicles";
import { Companies } from "./sections/Companies";
import { Clients } from "./sections/Clients";
import { PhoneNumbers } from "./sections/PhoneNumbers";
import { MobileUsers } from "./sections/MobileUsers";
import { Tariffs } from "./sections/Tariffs";
import { PaymentTypes } from "./sections/PaymentTypes";
import { Categories } from "./sections/Categories";
import { RideStatuses } from "./sections/RideStatuses";
import { Users } from "./sections/Users";
import { Zones } from "./sections/Zones";
import { Stands } from "./sections/Stands";
import { Pois } from "./sections/Pois";

import { t } from "../i18n";
import { LanguagePicker } from "../components/LanguagePicker";
import { ThemePicker } from "../components/ThemePicker";
import { Appearance } from "./sections/Appearance";
import { Brand } from "../components/Brand";
/** Selected record: an id, "new", or nothing. */
export type Sel = number | "new" | null;
export interface SectionProps { sel: Sel; go: (sel: Sel) => void }

interface SectionDef { key: string; label: string; component: ComponentType<SectionProps>; read?: Level; group: string }

const SECTIONS: SectionDef[] = [
  { key: "companies", label: t("Companies"), component: Companies, group: t("Customers") },
  { key: "clients", label: t("Clients"), component: Clients, group: t("Customers") },
  { key: "phone-numbers", label: t("Phone numbers"), component: PhoneNumbers, group: t("Customers") },
  { key: "mobile-users", label: t("App users"), component: MobileUsers, group: t("Customers") },
  { key: "drivers", label: t("Drivers"), component: Drivers, group: t("Fleet") },
  { key: "vehicles", label: t("Vehicles"), component: Vehicles, group: t("Fleet") },
  { key: "zones", label: t("Zones"), component: Zones, group: t("Map areas") },
  { key: "stands", label: t("Stands"), component: Stands, group: t("Map areas") },
  { key: "places", label: t("Places (POI)"), component: Pois, group: t("Map areas") },
  { key: "tariffs", label: t("Tariffs"), component: Tariffs, group: t("Settings") },
  { key: "payment-types", label: t("Payment types"), component: PaymentTypes, group: t("Settings") },
  { key: "categories", label: t("Categories"), component: Categories, group: t("Settings") },
  { key: "ride-statuses", label: t("Ride statuses"), component: RideStatuses, group: t("Settings") },
  { key: "users", label: t("Users"), component: Users, group: t("Settings"), read: "supervisor" },
  { key: "settings", label: t("System settings"), component: Settings, group: t("Settings"), read: "supervisor" },
  { key: "driver-app", label: t("Driver app"), component: DriverApp, group: t("Settings"), read: "supervisor" },
  { key: "invoices", label: t("Invoices"), component: InvoiceSettings, group: t("Settings"), read: "supervisor" },
  { key: "appearance", label: t("Appearance"), component: Appearance, group: t("Settings"), read: "supervisor" },
];

/** "#drivers/12" → { section: "drivers", sel: 12 }; "#drivers/new" → sel "new". */
function parseHash(): { section: string; sel: Sel } {
  const [section = "", id = ""] = location.hash.replace(/^#/, "").split("/");
  const sel: Sel = id === "new" ? "new" : /^\d+$/.test(id) ? Number(id) : null;
  return { section, sel };
}

/** Admin page (/dispatch/admin): master data, one section per table group. Opened from the call center header. */
export function Admin() {
  const visible = SECTIONS.filter(s => !s.read || can(s.read));
  const [route, setRoute] = useState(parseHash);
  useEffect(() => {
    const onHash = () => setRoute(parseHash());
    window.addEventListener("hashchange", onHash);
    return () => window.removeEventListener("hashchange", onHash);
  }, []);

  const current = visible.find(s => s.key === route.section) ?? visible[0];
  const go = useCallback((sel: Sel) => {
    location.hash = sel == null ? current.key : `${current.key}/${sel}`;
  }, [current.key]);
  const Section = current.component;
  const user = auth.user();

  return (
    <div className="admin">
      <header className="top">
        <Brand section={t("Admin")} />
        <TopNav />
        <span className="muted small">{t("Changes apply to the call center at once.")}</span>
        <LanguagePicker style={{ marginLeft: "auto" }} />
        <ThemePicker />
        <span className="user">{user?.name} <span className="muted small">({user?.roles.join(", ")})</span></span>
        <button onClick={() => void auth.logout()}>{t("Log out")}</button>
      </header>
      <nav className="admin-menu" aria-label={t("Admin sections")}>
        {[...new Set(visible.map(s => s.group))].map(group => (
          <div key={group}>
            <h2>{group}</h2>
            {visible.filter(s => s.group === group).map(s => (
              <a key={s.key} href={`#${s.key}`} className={s.key === current.key ? "active" : ""}>{s.label}</a>
            ))}
          </div>
        ))}
      </nav>
      <main className="admin-main">
        <Section key={current.key} sel={route.section === current.key ? route.sel : null} go={go} />
      </main>
    </div>
  );
}

/** List on the left, record on the right (or a hint when nothing is selected). */
export function Split({ list, children, hint, missing }: { list: ReactNode; children: ReactNode; hint: string; missing?: Error | null }) {
  const empty = Children.toArray(children).length === 0;
  return (
    <div className="split">
      {list}
      <div className="detail">
        {!empty ? children : missing ? <p className="error pad">{missing instanceof ApiError && missing.status === 404 ? t("This record doesn't exist (any more).") : missing.message}</p>
          : <p className="muted pad">{hint}</p>}
      </div>
    </div>
  );
}

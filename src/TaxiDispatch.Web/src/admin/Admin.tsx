import { Children, useCallback, useEffect, useState, type ComponentType, type ReactNode } from "react";
import { ApiError, auth } from "../api/client";
import { can, type Level } from "./useCrud";
import { TopNav } from "../components/TopNav";
import { Settings } from "./sections/Settings";
import { Drivers } from "./sections/Drivers";
import { Vehicles } from "./sections/Vehicles";
import { Companies } from "./sections/Companies";
import { Clients } from "./sections/Clients";
import { PhoneNumbers } from "./sections/PhoneNumbers";
import { Tariffs } from "./sections/Tariffs";
import { PaymentTypes } from "./sections/PaymentTypes";
import { Categories } from "./sections/Categories";
import { Users } from "./sections/Users";
import { Zones } from "./sections/Zones";
import { Stands } from "./sections/Stands";

/** Selected record: an id, "new", or nothing. */
export type Sel = number | "new" | null;
export interface SectionProps { sel: Sel; go: (sel: Sel) => void }

interface SectionDef { key: string; label: string; component: ComponentType<SectionProps>; read?: Level; group: string }

const SECTIONS: SectionDef[] = [
  { key: "companies", label: "Companies", component: Companies, group: "Customers" },
  { key: "clients", label: "Clients", component: Clients, group: "Customers" },
  { key: "phone-numbers", label: "Phone numbers", component: PhoneNumbers, group: "Customers" },
  { key: "drivers", label: "Drivers", component: Drivers, group: "Fleet" },
  { key: "vehicles", label: "Vehicles", component: Vehicles, group: "Fleet" },
  { key: "zones", label: "Zones", component: Zones, group: "Map areas" },
  { key: "stands", label: "Stands", component: Stands, group: "Map areas" },
  { key: "tariffs", label: "Tariffs", component: Tariffs, group: "Settings" },
  { key: "payment-types", label: "Payment types", component: PaymentTypes, group: "Settings" },
  { key: "categories", label: "Categories", component: Categories, group: "Settings" },
  { key: "users", label: "Users", component: Users, group: "Settings", read: "supervisor" },
  { key: "settings", label: "Commission & warnings", component: Settings, group: "Settings", read: "supervisor" },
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
        <h1>TaxiDispatch · Admin</h1>
        <TopNav />
        <span className="muted small">Changes apply to the call center at once.</span>
        <span className="user" style={{ marginLeft: "auto" }}>{user?.name} <span className="muted small">({user?.roles.join(", ")})</span></span>
        <button onClick={() => auth.set(null)}>Log out</button>
      </header>
      <nav className="admin-menu" aria-label="Admin sections">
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
        {!empty ? children : missing ? <p className="error pad">{missing instanceof ApiError && missing.status === 404 ? "This record doesn't exist (any more)." : missing.message}</p>
          : <p className="muted pad">{hint}</p>}
      </div>
    </div>
  );
}

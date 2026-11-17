import { can } from "../admin/useCrud";
import {
  ADMIN_PATH, CALL_CENTER_PATH, DASHBOARD_PATH, isAdminWindow, isDashboardWindow, isMapWindow, isRidesWindow,
  isStatementsWindow, openMapWindow, RIDES_PATH, STATEMENTS_PATH,
} from "../sync";

type Page = "dashboard" | "callcenter" | "rides" | "statements" | "admin";

const current = (): Page =>
  isDashboardWindow() ? "dashboard" : isAdminWindow() ? "admin" : isRidesWindow() ? "rides"
    : isStatementsWindow() ? "statements" : "callcenter";

/**
 * Menu between the screens. Leaving the call center opens the other page in its own tab so dispatching keeps running;
 * elsewhere the link opens in the same tab. The map always opens as its own window (second monitor).
 */
export function TopNav({ showMap = true }: { showMap?: boolean }) {
  if (isMapWindow()) return null;
  const here = current();
  const items: { page: Page; label: string; href: string; target: string; show: boolean }[] = [
    { page: "dashboard", label: "Dashboard", href: DASHBOARD_PATH, target: "taxi-dispatch-dashboard", show: can("supervisor") },
    { page: "callcenter", label: "Call center", href: CALL_CENTER_PATH, target: "taxi-dispatch-callcenter", show: true },
    { page: "rides", label: "Rides", href: RIDES_PATH, target: "taxi-dispatch-rides", show: true },
    { page: "statements", label: "Statements", href: STATEMENTS_PATH, target: "taxi-dispatch-statements", show: can("supervisor") },
    { page: "admin", label: "Admin", href: ADMIN_PATH, target: "taxi-dispatch-admin", show: true },
  ];
  return (
    <nav className="top-nav" aria-label="Screens">
      {items.filter(i => i.show).map(i => (
        <a key={i.page} href={i.href} className={i.page === here ? "active" : ""} aria-current={i.page === here ? "page" : undefined}
          onClick={e => {
            if (i.page === here) { e.preventDefault(); return; }
            if (here === "callcenter") { e.preventDefault(); window.open(i.href, i.target)?.focus(); }
          }}>
          {i.label}
        </a>
      ))}
      {showMap && <a href="#" onClick={e => { e.preventDefault(); openMapWindow(); }} title="Map on the second monitor">Map window</a>}
    </nav>
  );
}

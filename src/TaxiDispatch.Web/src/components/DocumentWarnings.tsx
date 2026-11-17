import { useEffect, useRef, useState } from "react";
import { useExpiringDocuments } from "../api/hooks";
import { docLabel } from "../format";
import { can } from "../admin/useCrud";
import { ADMIN_PATH } from "../sync";

/**
 * Header badge: driver / vehicle documents that expired or expire within the warning days (Admin → Settings).
 * Click for the list; supervisors can jump to the driver / vehicle in the admin page.
 */
export function DocumentWarnings() {
  const docs = useExpiringDocuments();
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);

  // the list is placed under the badge but kept inside the window (16 px margin) on narrow screens
  const [place, setPlace] = useState<{ top: number; left: number; width: number } | null>(null);
  useEffect(() => {
    if (!open) return;
    const position = () => {
      const r = ref.current?.getBoundingClientRect();
      if (!r) return;
      const width = Math.min(560, window.innerWidth - 32);
      setPlace({ top: r.bottom + 6, left: Math.max(16, Math.min(r.left, window.innerWidth - width - 16)), width });
    };
    position();
    const close = (e: MouseEvent) => { if (!ref.current?.contains(e.target as Node)) setOpen(false); };
    const esc = (e: KeyboardEvent) => { if (e.key === "Escape") setOpen(false); };
    document.addEventListener("mousedown", close);
    document.addEventListener("keydown", esc);
    window.addEventListener("resize", position);
    return () => {
      document.removeEventListener("mousedown", close);
      document.removeEventListener("keydown", esc);
      window.removeEventListener("resize", position);
    };
  }, [open]);

  const items = docs.data?.items ?? [];
  if (items.length === 0) return null;
  const expired = items.filter(d => d.daysLeft < 0).length;
  const admin = can("supervisor");

  return (
    <div className="doc-warn" ref={ref}>
      <button className={expired ? "danger" : "warn"} onClick={() => setOpen(o => !o)} aria-expanded={open}
        title={`Documents expired or expiring within ${docs.data!.days} days`}>
        ⚠ {items.length} document{items.length === 1 ? "" : "s"}
      </button>
      {open && (
        <div className="doc-warn-list" role="dialog" aria-label="Expiring documents"
          style={place ? { top: place.top, left: place.left, width: place.width } : { visibility: "hidden" }}>
          <table className="grid">
            <thead><tr><th>Driver / vehicle</th><th>Document</th><th>Valid until</th></tr></thead>
            <tbody>
              {items.map(d => {
                const section = d.ownerKind === "Driver" ? "drivers" : "vehicles";
                const name = <>{d.ownerName}{d.ownerNumber && <span className="muted"> #{d.ownerNumber}</span>}</>;
                return (
                  <tr key={`${d.ownerKind}-${d.ownerId}-${d.documentType}`} className={d.daysLeft < 0 ? "expired" : "soon"}>
                    <td>
                      {admin ? <a href={`${ADMIN_PATH}#${section}/${d.ownerId}`} target="taxi-dispatch-admin">{name}</a> : name}
                    </td>
                    <td>{docLabel(d.documentType)} <span className="muted small">{d.documentNumber}</span></td>
                    <td>
                      {new Date(d.validUntil).toLocaleDateString("sl-SI")}
                      <span className="small"> {d.daysLeft < 0 ? `(expired ${-d.daysLeft} d ago)` : d.daysLeft === 0 ? "(today)" : `(in ${d.daysLeft} d)`}</span>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

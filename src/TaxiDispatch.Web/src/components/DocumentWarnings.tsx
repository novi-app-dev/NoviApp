import { useEffect, useRef, useState } from "react";
import { useExpiringDocuments, useSnoozeDocuments } from "../api/hooks";
import { docLabel } from "../format";
import { can } from "../admin/useCrud";
import { ADMIN_PATH } from "../sync";

import { t, locale } from "../i18n";
/**
 * Header badge: driver / vehicle documents that expired or expire within the warning days (Admin → Settings).
 * Click for the list; supervisors can jump to the driver / vehicle in the admin page. "Hide 5 days" hides a warning
 * (or all) for the logged-in user until it comes back 5 days later (user's request).
 */
export function DocumentWarnings() {
  const docs = useExpiringDocuments();
  const snooze = useSnoozeDocuments();
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);

  // the list is placed under the badge but kept inside the window (16 px margin) on narrow screens
  const [place, setPlace] = useState<{ top: number; left: number; width: number } | null>(null);
  useEffect(() => {
    if (!open) return;
    const position = () => {
      const r = ref.current?.getBoundingClientRect();
      if (!r) return;
      const width = Math.min(660, window.innerWidth - 32);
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
        title={t("Documents expired or expiring within {n} days", { n: docs.data!.days })}>
        ⚠ {t("{n} documents", { n: items.length })}
      </button>
      {open && (
        <div className="doc-warn-list" role="dialog" aria-label={t("Expiring documents")}
          style={place ? { top: place.top, left: place.left, width: place.width } : { visibility: "hidden" }}>
          <div className="doc-warn-head">
            <span className="muted small">{t("Hidden warnings come back after {n} days.", { n: 5 })}</span>
            <button type="button" className="small" disabled={snooze.isPending} onClick={() => snooze.mutate(items)}>
              {t("Hide all for {n} days", { n: 5 })}
            </button>
          </div>
          <table className="grid">
            <thead><tr><th>{t("Driver / vehicle")}</th><th>{t("Document")}</th><th>{t("Valid until")}</th><th /></tr></thead>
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
                      {new Date(d.validUntil).toLocaleDateString(locale())}
                      <span className="small"> {d.daysLeft < 0 ? t("(expired {n} d ago)", { n: -d.daysLeft }) : d.daysLeft === 0 ? t("(today)") : t("(in {n} d)", { n: d.daysLeft })}</span>
                    </td>
                    <td className="doc-warn-hide">
                      <button type="button" className="small" disabled={snooze.isPending} onClick={() => snooze.mutate([d])}
                        title={t("Hide this warning and remind me again in {n} days", { n: 5 })}>{t("Hide {n} days", { n: 5 })}</button>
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

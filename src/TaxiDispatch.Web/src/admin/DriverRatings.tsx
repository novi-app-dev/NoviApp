import { useOne } from "./useCrud";
import type { DriverRatings as Ratings } from "../api/types";
import { starText } from "../components/RatingAlerts";
import { locale, t } from "../i18n";

/** Customers' ratings of the driver (ride-end email): average, count and the latest ones. Supervisors. */
export function DriverRatings({ driverId }: { driverId: number }) {
  const r = useOne<Ratings>(`/api/ratings/driver/${driverId}`);
  const d = r.data;
  return (
    <div className="record">
      <div className="record-head"><h2>{t("Customer ratings")}</h2></div>
      {!d ? <p className="muted">…</p> : d.count === 0 ? <p className="muted">{t("No ratings yet.")}</p> : (
        <>
          <p className="rating-average">
            <span className="stars">{starText(Math.round(d.average ?? 0))}</span>{" "}
            <strong>{d.average?.toLocaleString(locale(), { minimumFractionDigits: 1, maximumFractionDigits: 1 })}</strong>{" "}
            <span className="muted">{t("{n} ratings", { n: d.count })}</span>
          </p>
          <ul className="rating-list">
            {d.recent.map(x => (
              <li key={x.id}>
                <span className="stars">{starText(x.stars)}</span>{" "}
                <span className="muted">{new Date(x.createdAt).toLocaleDateString(locale())} · {t("Ride #{id}", { id: x.rideId })}</span>
                {x.comment && <div>{x.comment}</div>}
              </li>
            ))}
          </ul>
        </>
      )}
    </div>
  );
}

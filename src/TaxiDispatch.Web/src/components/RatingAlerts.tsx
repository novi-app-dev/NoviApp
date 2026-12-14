import { useCallback } from "react";
import { useRatingEvents } from "../api/live";
import type { RideRating } from "../api/types";
import { can } from "../admin/useCrud";
import { t } from "../i18n";
import { useToast } from "./Toast";

/** "★★☆☆☆" for 1–5 stars. */
export function starText(stars: number) {
  return "★".repeat(stars) + "☆".repeat(Math.max(0, 5 - stars));
}

/** Call center: supervisors / admins get a warning toast when a customer rates a ride 1–2 stars. Renders nothing. */
export function RatingAlerts() {
  const toast = useToast();
  const onRating = useCallback((r: RideRating) => {
    if (!can("supervisor")) return;
    const head = t("Ride #{id} rated {stars} by the customer", { id: r.rideId, stars: starText(r.stars) });
    const driver = r.driver ? ` · ${r.driver}` : "";
    toast(`${head}${driver}${r.comment ? `: “${r.comment}”` : ""}`, "warning");
  }, [toast]);
  useRatingEvents(onRating);
  return null;
}

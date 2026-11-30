import { useCallback } from "react";
import { useOfferEvents } from "../api/live";
import type { DeclinedOffer, RideOfferEvent } from "../api/types";
import { t } from "../i18n";
import { useToast } from "./Toast";

/** Text for a declined / unanswered offer (toast and board chip). */
export function declinedText(d: Pick<DeclinedOffer, "driver" | "answer">) {
  const driver = d.driver ?? t("The driver");
  return d.answer === "Timeout" ? t("No answer from {driver}", { driver }) : t("Declined by {driver}", { driver });
}

/**
 * Call center: a warning toast when a driver declines an offered ride in the driver app or doesn't answer in time
 * (the ride is then back in "Waiting for a car"). Renders nothing.
 */
export function OfferAlerts() {
  const toast = useToast();
  const onOffer = useCallback((e: RideOfferEvent) => {
    if (e.answer === "Declined" || e.answer === "Timeout")
      toast(t("Ride #{id}: {what}", { id: e.rideId, what: declinedText(e) }), "warning");
  }, [toast]);
  useOfferEvents(onOffer);
  return null;
}

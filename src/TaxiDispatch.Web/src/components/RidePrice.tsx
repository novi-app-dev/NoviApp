import type { RideStatus } from "../api/types";
import { money, priceRange } from "../format";
import { t } from "../i18n";

/** A ride has a ride price only once it was successful (completed; a deleted ride keeps it). API rule chk_rides_final_price. */
export const hasRidePrice = (status: RideStatus) => status === "Completed" || status === "Deleted";

interface Props {
  status: RideStatus;
  finalPrice: number | null;
  estimatedPriceMin: number | null;
  estimatedPriceMax: number | null;
}

/**
 * Price of a ride everywhere in the app: successful rides show the ride price; every other ride only the info price
 * (the estimate saved with the order), marked "info" so nobody takes it for what was charged.
 */
export function RidePrice({ status, finalPrice, estimatedPriceMin, estimatedPriceMax }: Props) {
  if (hasRidePrice(status))
    return finalPrice != null ? <>{money(finalPrice)}</> : <span className="muted">{t("no price")}</span>;
  const info = priceRange(estimatedPriceMin, estimatedPriceMax);
  return info == null ? <span className="muted">–</span>
    : <span className="info-price" title={t("Info price (estimate when ordered), not charged")}>{info} <small>{t("info")}</small></span>;
}

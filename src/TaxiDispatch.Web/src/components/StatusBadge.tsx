import { useRideStatuses } from "../api/hooks";
import type { RideStatus, RideStatusRow } from "../api/types";
import { RIDE_STATUS_LABEL } from "../format";

/**
 * Row of ride_statuses for a ride (same rule as RideStatusInfo.IdFor in the API): Ordered 0, Assigning 1, Assigned 2, PickedUp 3,
 * Completed 4, NoShow 5, Cancelled 6 when a driver had been assigned, else 7 (unprocessed), Deleted 8.
 */
export function rideStatusId(status: RideStatus, hadDriver: boolean): number {
  switch (status) {
    case "Ordered": return 0;
    case "Assigning": return 1;
    case "Assigned": return 2;
    case "PickedUp": return 3;
    case "Completed": return 4;
    case "NoShow": return 5;
    case "Cancelled": return hadDriver ? 6 : 7;
    case "Deleted": return 8;
    default: return 0;
  }
}

/** The table's name for the status; the built-in label while the table is loading. */
export function statusName(rows: RideStatusRow[] | undefined, status: RideStatus, hadDriver: boolean) {
  return rows?.find(r => r.id === rideStatusId(status, hadDriver))?.name ?? RIDE_STATUS_LABEL[status];
}

/** Background + readable text colour for a hex colour (dark text on light colours, white on dark ones). */
export function statusColors(hex: string | undefined) {
  if (!hex) return { background: "#e8ecf2", color: "#111" };
  const [r, g, b] = [0, 2, 4].map(i => parseInt(hex.slice(i, i + 2), 16) / 255);
  const lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;
  return { background: `#${hex}`, color: lum > 0.55 ? "#111" : "#fff" };
}

/** Ride status chip in the table's name and colour (ride_statuses). */
export function StatusBadge({ status, hadDriver }: { status: RideStatus; hadDriver: boolean }) {
  const rows = useRideStatuses().data;
  const row = rows?.find(r => r.id === rideStatusId(status, hadDriver));
  return (
    <span className="status-badge" style={statusColors(row?.color)}>{row?.name ?? RIDE_STATUS_LABEL[status]}</span>
  );
}

import { useQuery } from "@tanstack/react-query";
import { api, q } from "../api/client";
import type { CallerInfo, Paged, Ride } from "../api/types";
import { dateTime } from "../format";
import { StatusBadge, statusName } from "./StatusBadge";
import { useRideStatuses } from "../api/hooks";

import { t } from "../i18n";
const OPEN = new Set(["Ordered", "Assigning", "Assigned", "PickedUp"]);

export type CallerState =
  | { state: "none" } | { state: "loading" } | { state: "unknown"; info?: CallerInfo } | { state: "known"; info: CallerInfo };

interface Props {
  phone: string;                 // the number as looked up (empty = nothing yet)
  caller: CallerState;
  name: string;                  // client / company shown for the caller (may be set without a lookup)
  exceptRideId?: number;         // the ride being edited
  onOpenRide: (rideId: number) => void;
  onClear: () => void;           // "Not this caller"
}

/**
 * One line in the order form's title row, so the form never grows: who is calling (VIP / blocked), how many calls and
 * completed rides this number has, when it last called, and the status of its last ride (an active ride first, with
 * a button to open it).
 */
export function CallerSummary({ phone, caller, name, exceptRideId, onOpenRide, onClear }: Props) {
  const enabled = phone.replace(/\D/g, "").length >= 6;
  const statuses = useRideStatuses();
  const rides = useQuery({
    queryKey: ["caller-rides", phone],
    queryFn: () => api<Paged<Ride>>(`/api/rides?${q({ phone, pageSize: 20 })}`),
    enabled,
    staleTime: 15000,
  });
  if (caller.state === "loading") return <div className="caller-summary muted">{t("Looking up…")}</div>;
  if (!enabled && !name) return null;

  const info = caller.state === "known" || caller.state === "unknown" ? caller.info : undefined;
  const last = (rides.data?.items ?? []).filter(r => r.id !== exceptRideId)
    .sort((a, b) => Number(OPEN.has(b.status)) - Number(OPEN.has(a.status))
      || (b.pickupAt ?? b.createdAt).localeCompare(a.pickupAt ?? a.createdAt))[0];
  const client = info?.client;
  const unknown = !name && !(info?.isKnown);

  const facts = [
    info && t("{n} calls", { n: info.callCount }),
    info && t("{n} completed", { n: info.completedRides }),
    info && t("last call {time}", { time: info.lastCallAt ? dateTime(info.lastCallAt) : "—" }),
  ].filter(Boolean).join(" · ");
  const full = [name || (unknown ? t("Unknown number") : ""), facts,
    last && t("last ride #{id} {status}", { id: last.id, status: statusName(statuses.data, last.status, last.assignedAt != null || last.driverId != null) }) + (last.cancelReason ? ` (${last.cancelReason})` : ""),
    client?.isBlocked && client.notes ? t("Blocked: {notes}", { notes: client.notes }) : ""].filter(Boolean).join(" · ");

  return (
    <div className="caller-summary" title={full}>
      {name ? <b className="caller-name">{name}</b> : unknown && enabled && <span className="muted">{t("Unknown number")}</span>}
      {client?.isVip && <span className="chip vip">{t("VIP")}</span>}
      {client?.isBlocked && <span className="chip blocked">{t("BLOCKED")}</span>}
      {name && <button type="button" className="link" onClick={onClear}>{t("Not this caller")}</button>}
      {facts && <span className="caller-facts muted">{facts}</span>}
      {enabled && rides.data && (last ? (
        <span className="caller-last">
          <span className="muted">{t("last ride")}</span>
          <StatusBadge status={last.status} hadDriver={last.assignedAt != null || last.driverId != null} />
          <span className="muted">#{last.id}</span>
          {OPEN.has(last.status) && <button type="button" onClick={() => onOpenRide(last.id)}>{t("Open ride")}</button>}
        </span>
      ) : <span className="muted" title={t("Rides older than 90 days are in the archive")}>{t("no recent rides")}</span>)}
    </div>
  );
}

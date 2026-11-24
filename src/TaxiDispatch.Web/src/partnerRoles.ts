// Partner roles (API: Roles.InternalPartner / ExternalPartner). Partners only get the partner portal (/dispatch/partner).
import { auth } from "./api/client";

export const PARTNER_ROLES = { internal: "Internal partner", external: "External partner" } as const;

export const STAFF_ROLES = ["Administrator", "Supervisor", "Dispatcher"];

/** The logged-in user is an internal or external partner. */
export function isPartner() {
  const roles = auth.user()?.roles ?? [];
  return roles.includes(PARTNER_ROLES.internal) || roles.includes(PARTNER_ROLES.external);
}

export const PARTNER_PATH = `${import.meta.env.BASE_URL}partner`;
export const isPartnerWindow = () => location.pathname.replace(/\/$/, "").endsWith("/partner");

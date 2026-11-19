// Search settings for EntityPicker, shared by the sections.
import { q } from "../../api/client";
import type { AdminClient, AdminCompany, AdminVehicle } from "../types";

import { t } from "../../i18n";
export const companyPicker = {
  search: (text: string) => `/api/companies?${q({ search: text, pageSize: 10 })}`,
  toPicked: (c: AdminCompany) => ({ id: c.id, name: c.shortName ? `${c.name} (${c.shortName})` : c.name }),
  placeholder: t("Search companies…"),
};

export const clientPicker = {
  search: (text: string) => `/api/clients?${q({ search: text, pageSize: 10 })}`,
  toPicked: (c: AdminClient) => ({ id: c.id, name: c.company ? `${c.name} · ${c.company}` : c.name }),
  placeholder: t("Search clients…"),
};

/** Active vehicles only: a driver's default vehicle must be active (API rule). */
export const vehiclePicker = {
  search: (text: string) => `/api/vehicles?${q({ search: text, pageSize: 10 })}`,
  toPicked: (v: AdminVehicle) => ({ id: v.id, name: `${v.registration}${v.vehicleNumber ? ` (${v.vehicleNumber})` : ""} · ${v.make} ${v.model}` }),
  placeholder: t("Registration or car number…"),
};

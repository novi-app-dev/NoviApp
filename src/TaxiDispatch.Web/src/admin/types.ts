// API shapes used by the admin screens (DTOs as returned, requests as the API's *Request records).

export interface AdminDriver {
  id: number; name: string; surname: string; driverNumber: string | null; phone: string; email: string | null;
  hasPassword: boolean; blocked: boolean; companyId: number | null; company: string | null;
  defaultVehicleId: number | null; defaultVehicle: string | null; note: string | null; address: string | null;
  birthdate: string | null; commissionPercent: number | null; monthlyPayment: boolean; monthlyFee: number | null;
  active: boolean; deactivatedAt: string | null;
  hasPhoto: boolean;
}
export interface DriverRequest {
  name: string; surname: string; driverNumber: string | null; phone: string; email: string | null; password: string | null;
  blocked: boolean; companyId: number | null; defaultVehicleId: number | null; note: string | null; address: string | null;
  birthdate: string | null; commissionPercent: number | null; monthlyPayment: boolean; monthlyFee: number | null;
}

export type DriverDocumentType = "DrivingLicence" | "TaxiPermit";
export type VehicleDocumentType = "Registration" | "Insurance" | "TechnicalInspection" | "TaxiLicence";
export interface AdminDocument {
  id: number; documentType: string; documentNumber: string; licenceCategories?: string | null;
  issuedBy: string | null; issuedOn: string | null; validUntil: string;
}

export interface PaymentInfo {
  accountHolder: string; iban: string; bic: string | null; bankName: string | null; taxNumber: string | null; vatPayer: boolean;
}

export interface AdminVehicle {
  id: number; registration: string; vehicleNumber: string | null; make: string; model: string; color: string | null;
  year: number | null; seats: number; vin: string | null; companyId: number | null; company: string | null; blocked: boolean;
  note: string | null; active: boolean; deactivatedAt: string | null;
}
export type VehicleRequest = Omit<AdminVehicle, "id" | "company" | "active" | "deactivatedAt">;

export type CompanyType = "Internal" | "External";
export interface AdminCompany {
  id: number; name: string; shortName: string | null; category: string | null; companyType: CompanyType;
  phone: string | null; email: string | null; address: string | null; delayedPayment: boolean;
  defaultPaymentTypeId: number | null; defaultPaymentType: string | null; defaultTariffId: number | null; defaultTariff: string | null;
  discountPercent: number | null; signatureRequired: boolean; taxableEntity: boolean; defaultTaxRate: number | null; notes: string | null;
  taxId: string | null; postCode: string | null;
}
export type CompanyRequest = Omit<AdminCompany, "id" | "defaultPaymentType" | "defaultTariff">;

export interface AdminClient {
  id: number; name: string; companyId: number | null; company: string | null; address: string | null; notes: string | null;
  isVip: boolean; isBlocked: boolean;
}
export type ClientRequest = Omit<AdminClient, "id" | "company">;

export interface AdminPhoneNumber {
  id: number; phone: string; label: string | null; clientId: number | null; client: string | null;
  companyId: number | null; company: string | null; callCount: number; successCount: number;
  firstCallAt: string | null; lastCallAt: string | null;
}
export interface PhoneNumberRequest { phone: string; clientId: number | null; companyId: number | null; label: string | null }

export interface AdminTariff {
  id: number; name: string; startFee: number; priceKm: number; waitTimeHour: number; minDistance: number;
  priceEstimationPercentageMargin: number; isDefault: boolean;
}
export type TariffRequest = Omit<AdminTariff, "id">;

export interface AdminPaymentType { id: number; code: string; name: string; callCenter: boolean; user: boolean }
export type PaymentTypeRequest = Omit<AdminPaymentType, "id">;

export interface CategoryType { id: number; type: string; description: string | null }
export interface CategoryRequest { typeId: number; name: string; description: string | null }

export interface AdminUser {
  id: number; username: string; fullName: string; roleId: number; role: string; createdAt: string;
  disabledAt: string | null; isActive: boolean; extension: string | null; language: string;
  companyId: number | null; company: string | null; partnerCanSeeRides: boolean;
  /** Set while the login is locked after 5 wrong passwords. */
  lockedUntil: string | null;
}
export interface Role { id: number; role: string; description: string | null }

export type LatLonPair = [number, number];
export interface AdminZone {
  id: number; title: string; autodispatchDistanceLimit: number | null; driverPickupMaximumMinutes: number | null;
  backupZone1Id: number | null; backupZone2Id: number | null; backupZone3Id: number | null; backupZone4Id: number | null;
  backupZone5Id: number | null; orderValue: number; latCenter: number | null; lonCenter: number | null; polygon: LatLonPair[];
}
export interface ZoneRequest {
  title: string; autodispatchDistanceLimit: number | null; driverPickupMaximumMinutes: number | null;
  backupZoneIds: number[]; orderValue: number; polygon: LatLonPair[];
}
export interface AdminStand {
  id: number; title: string; backupStandId: number | null; orderValue: number;
  locationPolygon: LatLonPair[]; addressPolygon: LatLonPair[];
}
export type StandRequest = Omit<AdminStand, "id">;

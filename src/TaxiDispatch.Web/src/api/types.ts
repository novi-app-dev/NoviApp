// Shapes of the API's JSON (camelCase, enums as their C# names).

/** Assigning = car offered, waiting for the driver to confirm; Deleted = finished ride removed by a supervisor. */
export type RideStatus = "Ordered" | "Assigning" | "Assigned" | "PickedUp" | "Completed" | "Cancelled" | "NoShow" | "Deleted";
export type RideSource = "Phone" | "App" | "Web" | "Street" | "Telegram" | "Whatsapp" | "Viber" | "Signal";

export interface Category {
  id: number;
  typeId: number;
  type: string;
  name: string;
  description: string | null;
}

export interface Ride {
  id: number;
  status: RideStatus;
  source: RideSource;
  callId: number | null;
  /** When the dispatcher took the call the ride was ordered on (kept after the call is deleted). */
  callAnsweredAt: string | null;
  phoneNumberId: number | null;
  clientId: number | null;
  client: string | null;
  companyId: number | null;
  company: string | null;
  passengerName: string | null;
  passengerPhone: string | null;
  passengers: number;
  pickupAddress: string;
  pickupLat: number | null;
  pickupLng: number | null;
  destinationAddress: string | null;
  destinationLat: number | null;
  destinationLng: number | null;
  pickupAt: string | null;
  /** Pre-booking: minutes before pickup when it turns red in the Pre-booked list. */
  prebookAlertMinutes: number | null;
  routeDistanceKm: number | null;
  routeDurationMin: number | null;
  tariffId: number;
  tariff: string;
  paymentTypeId: number | null;
  paymentType: string | null;
  discountPercent: number | null;
  signatureRequired: boolean;
  estimatedPriceMin: number | null;
  estimatedPriceMax: number | null;
  finalPrice: number | null;
  finalDistanceKm: number | null;
  waitMinutes: number | null;
  /** Payment breakdown saved on completion (null otherwise): see components/RidePayment.tsx. */
  fullPrice?: number | null;
  discountAmount?: number | null;
  vatPercent?: number | null;
  vatAmount?: number | null;
  netPrice?: number | null;
  commissionPercent?: number | null;
  commissionAmount?: number | null;
  driverMonthlyPayment?: boolean | null;
  zoneId: number | null;
  zone: string | null;
  standId: number | null;
  stand: string | null;
  driverId: number | null;
  driver: string | null;
  driverNumber: string | null;
  vehicleId: number | null;
  vehicle: string | null;
  assignedAt: string | null;
  pickedUpAt: string | null;
  completedAt: string | null;
  cancelledAt: string | null;
  cancelReason: string | null;
  note: string | null;
  specialRequests: Category[];
  createdById: number;
  createdAt: string;
  /** Extra stops between pickup and destination, in order. */
  stops: RideStop[];
  /** Language of the ride-end email to the company (null = Slovenian). */
  mailLanguage?: MailLanguage | null;
  /** The driver tapped Arrived in the driver app (waiting at the pickup). */
  arrivedAt?: string | null;
  /** The app customer of the ride (found from the phone or sent by the app); gets the ride-end email. */
  mobileUserId?: number | null;
  mobileUser?: string | null;
  /** Ordered ride whose last offer the driver declined or let time out (driver app). */
  declinedOffer?: DeclinedOffer | null;
}

export type OfferAnswer = "Accepted" | "Declined" | "Timeout" | "Withdrawn";

export interface DeclinedOffer { driverId: number; driver: string | null; answer: OfferAnswer; answeredAt: string }

/** Pushed when a driver answered an offer in the driver app (or let it time out). */
/** A customer's ride rating (ride-end email link). */
export interface RideRating { id: number; rideId: number; stars: number; comment: string | null; driverId: number | null; driver: string | null; createdAt: string }
export interface DriverRatings { average: number | null; count: number; recent: RideRating[] }
/** byStars: index 0 = 1 star … 4 = 5 stars; low = 1–2 star ratings. */
export interface RatingStats { average: number | null; count: number; byStars: number[]; low: RideRating[] }
export interface RideOfferEvent { rideId: number; driverId: number; driver: string | null; answer: OfferAnswer }

/** An extra stop on the way; lat/lng null = the API looks the address up. */
export interface RideStop { address: string; lat: number | null; lng: number | null }

/** A row of ride_statuses: the name and colour shown for a ride status (colour = hex without '#'). */
export interface RideStatusRow { id: number; name: string; color: string }

/** Most stops a ride may have (RideStop.Max in the API). */
export const MAX_STOPS = 3;

export interface RideRequest {
  callId?: number | null;
  source: RideSource;
  clientId: number | null;
  companyId: number | null;
  passengerName: string | null;
  passengerPhone: string | null;
  passengers: number;
  pickupAddress: string;
  pickupLat: number | null;
  pickupLng: number | null;
  destinationAddress: string | null;
  destinationLat: number | null;
  destinationLng: number | null;
  pickupAt: string | null;
  tariffId: number | null;
  paymentTypeId: number | null;
  categoryIds: number[] | null;
  note: string | null;
  /** null = the stand of the pickup address (worked out by the API), 0 = no stand. */
  standId?: number | null;
  /** Pre-booking: minutes before pickup when it turns red (null = the default setting). */
  prebookAlertMinutes?: number | null;
  /** null = the zone of the pickup address (worked out by the API), 0 = no zone. */
  zoneId?: number | null;
  /** Replaces the ride's stops (in order); left out on an edit = unchanged. */
  stops?: RideStop[];
  /** Language of the ride-end email to the company (null = Slovenian). */
  mailLanguage?: MailLanguage | null;
}

export type UnitStatusName = "offline" | "free" | "assigning" | "to_customer" | "with_customer" | "unknown";

export interface UnitVehicle {
  id: number;
  vehicleNumber: string;
  registration: string;
  make: string;
  model: string;
  color: string | null;
}

export interface UnitDriver {
  id: number;
  name: string;
  driverNumber: string | null;
  phone: string | null;
}

export interface Unit {
  /** The position comes from the driver app, not the fleet feed. */
  fromApp?: boolean;
  feedId: number;
  title: string;
  lat: number;
  lng: number;
  heading: number;
  status: number;
  statusName: UnitStatusName;
  vehicle: UnitVehicle | null;
  drivers: UnitDriver[];
  ride: { id: number; status: RideStatus; pickupAddress: string; destinationAddress: string | null; passengerName: string | null } | null;
  /** Categories of the vehicle and its driver(s). */
  categoryIds: number[];
  /** Driver logged in to the car with the driver app (running shift); pauseStartedAt set = on pause. */
  shift?: { id: number; driverId: number; driver: string; startedAt: string; pauseStartedAt: string | null } | null;
}

export interface UnitsResponse {
  feedOk: boolean;
  fetchedAt: string | null;
  failingSince: string | null;
  units: Unit[];
}

export interface NearestUnit {
  feedId: number;
  title: string;
  lat: number;
  lng: number;
  heading: number;
  vehicle: UnitVehicle;
  driver: UnitDriver | null;
  distanceKm: number;
  etaMin: number | null;
  byRoad: boolean;
  missingSpecialRequests: Category[];
}

export interface ExpiringDocument {
  ownerKind: "Driver" | "Vehicle"; ownerId: number; ownerName: string; ownerNumber: string | null;
  documentType: string; documentNumber: string; validUntil: string; daysLeft: number;
}

export interface ExpiringDocuments { days: number; today: string; items: ExpiringDocument[] }

export interface AssignResult {
  expiredDocuments: ExpiringDocument[];
  missingSpecialRequests: Category[];
}

export interface Estimate {
  tariffId: number;
  tariff: string;
  discountPercent: number | null;
  distanceKm: number | null;
  durationMin: number | null;
  priceMin: number | null;
  priceMax: number | null;
  shape: [number, number][] | null;
}

export interface GeoPlace {
  displayName: string;
  lat: number;
  lng: number;
  category: string | null;
  type: string | null;
}

/** A saved place near a map click (GET /api/geo/nearby). */
export interface NearbyPlace {
  displayName: string;
  lat: number;
  lng: number;
  category: string;
  distanceM: number;
}

export interface GeoRoute {
  distanceKm: number;
  durationMin: number;
  shape: [number, number][] | null;
}

export interface CallerInfo {
  phoneNumberId: number;
  phone: string;
  label: string | null;
  callCount: number;
  successCount: number;
  lastCallAt: string | null;
  client: { id: number; name: string; address: string | null; notes: string | null; isVip: boolean; isBlocked: boolean } | null;
  company: {
    id: number; name: string; shortName: string | null; address: string | null; notes: string | null;
    signatureRequired: boolean; delayedPayment: boolean;
    defaultPaymentTypeId: number | null; defaultTariffId: number | null; discountPercent: number | null;
  } | null;
  specialRequests: Category[];
  isKnown: boolean;
  /** Completed rides from this number (incl. the archive). */
  completedRides: number;
  /** An app user with this number has an email: they get the ride-end email. */
  appUserHasEmail?: boolean;
}

/** A company as listed by /api/companies, the fields the order form uses. */
export interface PartnerCompany {
  id: number; name: string; shortName: string | null; companyType: "Internal" | "External"; address: string | null;
  notes: string | null; signatureRequired: boolean; delayedPayment: boolean; discountPercent: number | null;
  defaultTariffId: number | null; defaultPaymentTypeId: number | null;
  /** Gets the ride-end email when set. */
  email: string | null;
}

export interface Tariff {
  id: number;
  name: string;
  isDefault: boolean;
}

export interface PaymentType {
  id: number;
  code: string;
  name: string;
  callCenter: boolean;
}

export interface Driver {
  id: number;
  name: string;
  surname: string;
  driverNumber: string | null;
  phone: string;
  blocked: boolean;
  active: boolean;
  defaultVehicleId: number | null;
  defaultVehicle: string | null;
}

export interface Paged<T> {
  items: T[];
  total: number;
}

/** GET /api/zones/locate: the zone and stand (by its address area) a point lies in. */
export interface AreaHit { zoneId: number | null; zone: string | null; standId: number | null; stand: string | null }

export interface QueuedCar {
  position: number; feedId: number; title: string; since: string; waitingMin: number;
  vehicle: UnitVehicle | null; driver: UnitDriver | null;
}
/** GET /api/stands/queues: every stand with its free cars, first in line first. */
export interface StandQueue { standId: number; title: string; cars: QueuedCar[] }

/** GET /api/stands (only what the screens need). */
export interface StandArea { id: number; title: string; locationPolygon: [number, number][] }

export type SuggestionSource = "Stand" | "BackupStand" | "Zone" | "BackupZone" | "Nearest" | "None";
/** GET /api/units/suggest, /api/rides/{id}/suggestion: the car to send and why. */
export interface CarSuggestion { car: NearestUnit | null; source: SuggestionSource; area: string | null; queuePosition: number | null }

// --- Driver messages (MessagesController) ---
export interface MessageDriver {
  id: number;
  name: string;
  surname: string;
  driverNumber: string | null;
  /** Number of the driver's default car (= car title on the map). */
  vehicle: string | null;
  active: boolean;
}

export interface DriverMessage {
  id: number;
  driverId: number;
  driverName: string;
  direction: "ToDriver" | "FromDriver";
  text: string;
  sentAt: string;
  sentById: number | null;
  sentBy: string | null;
  readAt: string | null;
  rideId: number | null;
  /** Set on a driver's copy of a message to many drivers. */
  broadcastId: number | null;
}

export type BroadcastAudience = "All" | "Working";
export interface Broadcast { id: number; audience: BroadcastAudience; text: string; sentBy: string; sentAt: string; recipients: number; read: number }
/** working = drivers of cars online now (null while the car feed is down). */
export interface BroadcastRecipients { all: number; working: number | null; feedOk: boolean }

export interface Conversation { driver: MessageDriver; last: DriverMessage; unread: number }
export interface MessageThread { driver: MessageDriver; messages: DriverMessage[]; more: boolean }
export interface UnreadMessages { count: number; driverIds: number[] }
export interface CannedMessage { id: number; text: string }

/** Languages of the ride-end email (the API's Languages.Supported); null on a ride = the default from System settings (sl). */
export const MAIL_LANGUAGES = ["sl", "en", "de", "sr"] as const;
export type MailLanguage = (typeof MAIL_LANGUAGES)[number];

export type RideEmailStatus = "Pending" | "Sent" | "Failed";
export type RideEmailRecipient = "Company" | "AppUser";

/** A ride-end email to the company or the ride's app user (GET /api/rides/{id}/emails). */
export interface RideEmail {
  id: number;
  status: RideEmailStatus;
  toAddress: string;
  language: MailLanguage;
  attempts: number;
  lastError: string | null;
  createdAt: string;
  sentAt: string | null;
  nextAttemptAt: string;
  /** true = sent when the ride was completed; false = sent again by a dispatcher. */
  automatic: boolean;
  createdBy: string | null;
  recipient: RideEmailRecipient;
}

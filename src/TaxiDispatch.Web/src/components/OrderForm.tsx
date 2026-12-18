import { useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import { useMediaQuery } from "../useMediaQuery";
import { useQueryClient } from "@tanstack/react-query";
import { api, ApiError, q } from "../api/client";
import {
  refreshAll, rideApi, useCategories, useEstimate, useLocate, useNearestToPoint, useOrderFormSetting, usePrebookSetting, useSuggestionForPoint, usePartnerCompanies, usePaymentTypes, useTariffs,
  useRideEmailSetting,
} from "../api/hooks";
import { OrderMap, type MapPlaces } from "./OrderMap";
import { MAIL_LANGUAGES, MAX_STOPS, type MailLanguage, type CallerInfo, type Category, type GeoPlace, type Ride, type RideRequest } from "../api/types";
import type { LiveCall } from "../api/live";
import { fromLocalInput, priceRange, suggestionReason, toLocalInput } from "../format";
import { AddressInput, emptyAddr, shortPlace, type Addr } from "./AddressInput";
import { CompanyInput } from "./CompanyInput";
import { AreaFields, type AreaChoice } from "./PickupArea";
import { focusFirstStop, handleFormKeys } from "./formKeys";
import { effectiveTabOrder } from "../tabOrder";
import { CallerSummary, type CallerState } from "./CallerHistory";
import type { Draft, LatLng } from "./DispatchMap";
import { useToast } from "./Toast";

import { t } from "../i18n";
interface Props {
  ride?: Ride; // edit when set
  onDraft: (d: Draft | null) => void;
  onPickOnMap: (cb: (p: LatLng) => void) => void;
  picking: boolean;
  onMapPick: (p: LatLng) => void;   // click on the form map while picking
  onSaved: (rideId: number) => void;
  onClose: () => void;
  /** Opens one of the caller's open rides instead (the call is about a ride already ordered). */
  onOpenRide: (rideId: number) => void;
  /** New order for a phone call (phone system): caller already looked up; the ride is linked to the call. */
  call?: LiveCall;
}

type Caller = CallerState;

/** Below this window height the less used fields go back under the map (the left column would overflow). */
const COMPACT_ORDER_FORM = "(max-height: 860px)";

export function OrderForm({ ride, onDraft, onPickOnMap, picking, onMapPick, onSaved, onClose, onOpenRide, call }: Props) {
  const toast = useToast();
  const qc = useQueryClient();
  const tariffs = useTariffs();
  const paymentTypes = usePaymentTypes();
  const categories = useCategories();
  const partners = usePartnerCompanies();

  const callPhone = call && call.caller.phone !== "ANONYMOUS" ? call.caller.phone : "";
  const [phone, setPhone] = useState(ride?.passengerPhone ?? callPhone);
  const [lookedUp, setLookedUp] = useState(ride?.passengerPhone ?? callPhone);
  const [caller, setCaller] = useState<Caller>({ state: "none" });
  const [clientId, setClientId] = useState(ride?.clientId ?? null);
  const [companyId, setCompanyId] = useState(ride?.companyId ?? null);
  const [clientLabel, setClientLabel] = useState(ride?.client ?? "");
  // name of the ride's / caller's company, in case it isn't an external partner (not in the drop-down list)
  const [companyName, setCompanyName] = useState(ride?.company ?? "");
  const [passengerName, setPassengerName] = useState(ride?.passengerName ?? "");
  const [passengers, setPassengers] = useState(ride?.passengers ?? 1);
  const [pickup, setPickup] = useState<Addr>(ride ? { text: ride.pickupAddress, lat: ride.pickupLat, lng: ride.pickupLng } : emptyAddr);
  // extra stops on the way (pickup → 1 → 2 → destination); empty lines are dropped on save
  const [stops, setStops] = useState<Addr[]>(ride?.stops.map(s => ({ text: s.address, lat: s.lat, lng: s.lng })) ?? []);
  const [newStop, setNewStop] = useState(-1); // the stop just added gets the focus
  const setStop = (i: number) => (a: Addr) => setStops(list => list.map((s, j) => (j === i ? a : s)));
  const [destination, setDestination] = useState<Addr>(ride?.destinationAddress
    ? { text: ride.destinationAddress, lat: ride.destinationLat, lng: ride.destinationLng } : emptyAddr);
  const [asap, setAsap] = useState(!ride?.pickupAt);
  const [pickupAt, setPickupAt] = useState(toLocalInput(ride?.pickupAt ?? null));
  // pre-booking: minutes before pickup when it turns red in the Pre-booked list (null = the setting's default)
  const prebook = usePrebookSetting();
  const [alertMinutes, setAlertMinutes] = useState<number | null>(ride?.prebookAlertMinutes ?? null);
  const shownAlert = alertMinutes ?? prebook.data?.defaultMinutes ?? null;
  const [tariffId, setTariffId] = useState<number | null>(ride?.tariffId ?? null);
  const [paymentTypeId, setPaymentTypeId] = useState<number | null>(ride?.paymentTypeId ?? null);
  const [categoryIds, setCategoryIds] = useState<number[]>(ride?.specialRequests.map(c => c.id) ?? []);
  const [note, setNote] = useState(ride?.note ?? "");
  // language of the ride-end email (only asked when the company has an email address; null = Slovenian)
  const [mailLanguage, setMailLanguage] = useState<MailLanguage | null>(ride?.mailLanguage ?? null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  const pickupPoint = useMemo<LatLng | null>(() => (pickup.lat != null ? [pickup.lat, pickup.lng!] : null), [pickup.lat, pickup.lng]);
  // nearest free cars only matter while the ride has no car yet (new order or waiting for a car)
  const showCars = !ride || ride.status === "Ordered";
  const cars = useNearestToPoint(showCars ? pickupPoint : null, categoryIds, 3);

  // zone + stand: filled in from the pickup point (zone polygon / stand address polygon holding it) until the
  // dispatcher picks one; a new pickup point starts over. Editing a ride keeps its zone and stand until the pickup moves.
  const pickupKey = pickupPoint ? `${pickupPoint[0]},${pickupPoint[1]}` : null;
  const initialPickupKey = useRef(pickupKey);
  const [zone, setZone] = useState<AreaChoice>({ id: ride?.zoneId ?? null, manual: false });
  const [stand, setStand] = useState<AreaChoice>({ id: ride?.standId ?? null, manual: false });
  const located = useLocate(pickupPoint);
  useEffect(() => {
    if (pickupKey === initialPickupKey.current) return;
    initialPickupKey.current = "moved";          // from now on every change of the pickup counts
    setZone(z => ({ id: pickupKey == null ? null : z.id, manual: false }));
    setStand(s => ({ id: pickupKey == null ? null : s.id, manual: false }));
  }, [pickupKey]);
  useEffect(() => {
    if (!located.data || initialPickupKey.current !== "moved") return;
    const hit = located.data;
    setZone(z => (z.manual ? z : { id: hit.zoneId, manual: false }));
    setStand(s => (s.manual ? s : { id: hit.standId, manual: false }));
  }, [located.data]);
  // shown value (chosen or found) is sent as is, 0 = none; nothing found yet → null, the API decides after geocoding
  const areaValue = (c: AreaChoice) => (c.manual || c.id != null ? c.id ?? 0 : null);

  // keyboard: Tab / Enter follow the order set in System settings; the form starts on its first field
  const formRef = useRef<HTMLFormElement>(null);
  const orderSetting = useOrderFormSetting();
  const tabOrder = useMemo(() => effectiveTabOrder(orderSetting.data?.tabOrder), [orderSetting.data]);
  const focused = useRef(false);
  useEffect(() => {
    if (focused.current || orderSetting.isPending || !formRef.current) return;
    focused.current = true;
    focusFirstStop(formRef.current, tabOrder);
  }, [orderSetting.isPending, tabOrder]);

  // located stops, in order (a stop still being typed is left out of the estimate until it is found)
  const stopPoints = useMemo(() => stops.filter(s => s.text.trim() && s.lat != null).map(s => [s.lat!, s.lng!] as LatLng), [stops]);
  const stopKey = stopPoints.map(p => p.join(",")).join(";");
  const estimate = useEstimate(pickup.lat != null && destination.lat != null ? {
    pickupLat: pickup.lat, pickupLng: pickup.lng!, destinationLat: destination.lat, destinationLng: destination.lng!,
    tariffId, companyId, clientId,
    stops: stopPoints.map(([lat, lng]) => ({ lat, lng })),
  } : null);

  // show the addresses and the route on the map
  useEffect(() => {
    onDraft({
      pickup: pickup.lat != null ? [pickup.lat, pickup.lng!] : null,
      destination: destination.lat != null ? [destination.lat, destination.lng!] : null,
      stops: stopPoints,
      shape: estimate.data?.shape ?? null,
    });
    // stopKey stands for stopPoints
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [pickup.lat, pickup.lng, destination.lat, destination.lng, stopKey, estimate.data, onDraft]);
  useEffect(() => () => onDraft(null), [onDraft]);

  // order for a phone call: the API already looked the caller up
  useEffect(() => {
    if (!call || ride) return;
    setCaller(call.caller.isKnown ? { state: "known", info: call.caller } : { state: "unknown", info: call.caller });
    if (call.caller.isKnown) void applyCaller(call.caller);
    // once, for the call the form was opened with
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [call?.callId]);

  async function lookup() {
    const p = phone.trim();
    if (p === lookedUp) return;
    setLookedUp(p);
    if (p.replace(/\D/g, "").length < 6) { setCaller({ state: "none" }); return; }
    setCaller({ state: "loading" });
    try {
      const info = await api<CallerInfo>(`/api/phone-numbers/lookup/${encodeURIComponent(p)}`);
      setCaller({ state: "known", info });
      applyCaller(info);
    } catch (e) {
      setCaller(e instanceof ApiError && e.status === 404 ? { state: "unknown" } : { state: "none" });
      if (!(e instanceof ApiError && e.status === 404)) toast((e as Error).message, "error");
    }
  }

  /** Fills in who is calling and, for a new order, the company's defaults and its address as pickup. */
  async function applyCaller(info: CallerInfo) {
    setClientId(info.client?.id ?? null);
    setCompanyId(info.company?.id ?? null);
    setClientLabel(info.client?.name ?? "");
    setCompanyName(info.company?.name ?? "");
    if (ride) return;
    if (info.client && !passengerName) setPassengerName(info.client.name);
    if (info.company) {
      setTariffId(info.company.defaultTariffId);
      // the API rejects payment types the call center can't use, with a clear message
      setPaymentTypeId(info.company.defaultPaymentTypeId);
    }
    setCategoryIds(info.specialRequests.map(c => c.id));
    const address = info.client?.address ?? info.company?.address;
    if (address && !pickup.text) {
      setPickup({ text: address, lat: null, lng: null });
      const hit = (await api<GeoPlace[]>(`/api/geo/search?${q({ q: address, limit: 1 })}`).catch(() => []))[0];
      if (hit) setPickup(cur => (cur.text === address ? { text: address, lat: hit.lat, lng: hit.lng } : cur));
    }
  }

  function clearCaller() {
    setClientId(null); setCompanyId(null); setClientLabel(""); setCompanyName(""); setCaller({ state: "none" });
  }

  /** Company picked by hand: its tariff, payment type and special requests, and its address as pickup when empty. */
  async function chooseCompany(id: number | null) {
    setCompanyId(id);
    const c = partners.data?.find(x => x.id === id) ?? null;
    setCompanyName(c?.name ?? "");
    setTariffId(c?.defaultTariffId ?? null);
    setPaymentTypeId(c?.defaultPaymentTypeId ?? null);
    if (!c) { setCategoryIds([]); return; }
    const requests = await api<Category[]>(`/api/companies/${c.id}/categories`).catch(() => null);
    if (requests) setCategoryIds(requests.map(r => r.id));
    if (c.address && !pickup.text) {
      const address = c.address;
      setPickup({ text: address, lat: null, lng: null });
      const hit = (await api<GeoPlace[]>(`/api/geo/search?${q({ q: address, limit: 1 })}`).catch(() => []))[0];
      if (hit) setPickup(cur => (cur.text === address ? { text: address, lat: hit.lat, lng: hit.lng } : cur));
    }
  }

  // 📍 then a click: the street address of the point, plus the closest saved places to choose from — in a popup at the
  // click on the form's map (user's choice), or in the field's list after a click on the map window
  const formMapClick = useRef(false);
  const pickSeq = useRef(0);
  const [mapPlaces, setMapPlaces] = useState<MapPlaces | null>(null);
  const pickFor = (set: (a: Addr) => void) => () => onPickOnMap(async ([lat, lng]) => {
    const onFormMap = formMapClick.current;
    formMapClick.current = false;
    const seq = ++pickSeq.current;
    const fromMap = !onFormMap;
    set({ text: `${lat.toFixed(5)}, ${lng.toFixed(5)}`, lat, lng, fromMap });
    if (onFormMap) {
      const entry: MapPlaces = {
        point: [lat, lng],
        onChoose: p => { pickSeq.current++; set({ text: p.displayName, lat: p.lat, lng: p.lng }); setMapPlaces(null); },
        onClose: () => setMapPlaces(cur => (cur === entry ? null : cur)),
      };
      setMapPlaces(entry);
    } else setMapPlaces(null);
    const place = await api<GeoPlace>(`/api/geo/reverse?${q({ lat, lng })}`).catch(() => null);
    if (place && seq === pickSeq.current) set({ text: shortPlace(place.displayName), lat, lng, fromMap });
  });

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (!asap && !pickupAt) { setError(t("Enter the pickup time or choose As soon as possible")); return; }
    setSaving(true);
    setError("");
    const body: RideRequest = {
      source: ride?.source ?? "Phone",
      clientId, companyId,
      passengerName: passengerName.trim() || null,
      passengerPhone: phone.trim() || null,
      passengers,
      pickupAddress: pickup.text.trim(), pickupLat: pickup.lat, pickupLng: pickup.lng,
      destinationAddress: destination.text.trim() || null,
      destinationLat: destination.text.trim() ? destination.lat : null,
      destinationLng: destination.text.trim() ? destination.lng : null,
      stops: stops.filter(s => s.text.trim()).map(s => ({ address: s.text.trim(), lat: s.lat, lng: s.lng })),
      pickupAt: asap ? null : fromLocalInput(pickupAt),
      prebookAlertMinutes: asap ? null : shownAlert,
      tariffId, paymentTypeId, categoryIds, note: note.trim() || null,
      mailLanguage,
      zoneId: areaValue(zone), standId: areaValue(stand),
      callId: ride ? undefined : call?.callId ?? null,
    };
    try {
      let id: number;
      if (ride) { await rideApi.update(ride.id, body); id = ride.id; }
      else id = (await rideApi.create(body)).id;
      refreshAll(qc);
      toast(ride ? t("Ride #{id} changed", { id }) : t("Ride #{id} ordered", { id }), "success");
      onSaved(id);
    } catch (err) {
      setError((err as Error).message);
    } finally {
      setSaving(false);
    }
  }

  const byType = useMemo(() => groupByType(categories.data ?? []), [categories.data]);
  const defaultTariff = tariffs.data?.find(tItem => tItem.isDefault);
  const info = caller.state === "known" ? caller.info : null;
  const selectedCompany = partners.data?.find(c => c.id === companyId);
  // the ride email goes to the company and / or the caller's app user: then the order chooses its language
  const callerInfo = caller.state === "known" || caller.state === "unknown" ? caller.info : undefined;
  // untouched = null: the API then uses the default from System settings (shown preselected)
  const defaultMailLanguage = useRideEmailSetting().data?.language ?? "sl";
  const mailsCompany = !!selectedCompany?.email || !!callerInfo?.appUserHasEmail || ride?.mobileUserId != null;
  const est = estimate.data;
  // the car to send: stand queue → backup stand → zone → backup zones → nearest (the API decides; shown with ★)
  const suggestion = useSuggestionForPoint(showCars ? pickupPoint : null, areaValue(stand), areaValue(zone), categoryIds);
  const likely = suggestion.data?.car ?? null;
  // map + list: the nearest cars, with the suggested one first even when it isn't among them
  const shownCars = likely ? [likely, ...(cars.data ?? []).filter(c => c.feedId !== likely.feedId)].slice(0, 3) : cars.data ?? [];
  const wantedNames = (categories.data ?? []).filter(c => categoryIds.includes(c.id)).map(c => c.name);

  // tall screens (user's choice): pickup time under the phone row and tariff + payment under the company, in the left
  // column; short screens: both back under the map so the form never scrolls
  const compact = useMediaQuery(COMPACT_ORDER_FORM);
  const pickupTimeField = (
        <div className="field" data-field="pickupTime">
          <label>{t("Pickup time")}</label>
          <div className="row pickup-time-row">
            <label className="check"><input type="checkbox" checked={asap} onChange={e => setAsap(e.target.checked)} />{" "}{t("As soon as possible")}</label>
            {!asap && <input type="datetime-local" value={pickupAt} onChange={e => setPickupAt(e.target.value)} aria-label={t("Pickup time")} />}
            {!asap && (
              <select className="prebook-alert" value={shownAlert ?? ""} onChange={e => setAlertMinutes(Number(e.target.value))}
                aria-label={t("Send ahead")} title={t("Turns red in the Pre-booked list this many minutes before pickup")}>
                {[...new Set([...(prebook.data?.options ?? []), ...(shownAlert != null ? [shownAlert] : [])])].sort((a, b) => a - b)
                  .map(m => <option key={m} value={m}>{t("{n} min before", { n: m })}</option>)}
              </select>
            )}
          </div>
        </div>
  );
  const tariffRow = (
        <div className="row">
          <div className="field grow" data-field="tariff">
            <label htmlFor="tariff">{t("Tariff")}</label>
            <select id="tariff" value={tariffId ?? ""} onChange={e => setTariffId(e.target.value ? Number(e.target.value) : null)}>
              <option value="">{companyId ? t("Company default") : defaultTariff ? t("Default ({tariff})", { tariff: defaultTariff.name }) : t("Default")}</option>
              {tariffs.data?.map(tItem => <option key={tItem.id} value={tItem.id}>{tItem.name}</option>)}
            </select>
          </div>
          <div className="field grow" data-field="payment">
            <label htmlFor="payment">{t("Payment")}</label>
            <select id="payment" value={paymentTypeId ?? ""} onChange={e => setPaymentTypeId(e.target.value ? Number(e.target.value) : null)}>
              <option value="">{companyId ? t("Company default") : t("Not set")}</option>
              {paymentTypes.data?.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
            </select>
          </div>
          {/* the company / app user gets an email when the ride is completed: in which language */}
          {mailsCompany && (
            <div className="field narrow mail-language" data-field="mailLanguage">
              <label htmlFor="mailLanguage" title={t("Language of the ride email to the company")}>{t("Email")}</label>
              <select id="mailLanguage" value={mailLanguage ?? defaultMailLanguage} title={t("Language of the ride email to the company")}
                onChange={e => setMailLanguage(e.target.value as MailLanguage)}>
                {MAIL_LANGUAGES.map(l => <option key={l} value={l}>{l.toUpperCase()}</option>)}
              </select>
            </div>
          )}
        </div>
  );

  return (
    <form className="panel order" onSubmit={submit} ref={formRef} onKeyDown={e => handleFormKeys(e, tabOrder)}>
      <div className="panel-head">
        <h2>{ride ? t("Edit ride #{id}", { id: ride.id }) : t("New order")}</h2>
        {/* who is calling, in the title row so the form below never moves */}
        <CallerSummary phone={lookedUp} caller={caller} name={clientLabel || info?.company?.name || ""} exceptRideId={ride?.id}
          onOpenRide={onOpenRide} onClear={clearCaller} />
        <button type="button" className="icon" onClick={onClose} aria-label={t("Close")}>×</button>
      </div>

      {/* phone, passenger name and passengers on one line; caller details below */}
      <div className="row">
        <div className="field phone" data-field="phone">
          <label htmlFor="phone">{t("Phone")}</label>
          <input id="phone" value={phone} onChange={e => setPhone(e.target.value)} onBlur={lookup}
            placeholder="041 123 456" inputMode="tel" />
        </div>
        <div className="field grow" data-field="passengerName">
          <label htmlFor="pname">{t("Passenger name")}</label>
          <input id="pname" value={passengerName} onChange={e => setPassengerName(e.target.value)} maxLength={200} />
        </div>
        <div className="field narrow" data-field="passengers">
          <label htmlFor="pax">{t("Passengers")}</label>
          <input id="pax" title={t("Number of passengers")} type="number" min={1} max={20} value={passengers} onChange={e => setPassengers(Number(e.target.value) || 1)} />
        </div>
      </div>

      {/* the fields on the left; map, estimate and nearest cars on the right (CSS order) */}
      <div className="order-body">
      <aside className="order-side">
      {pickup.lat != null && destination.lat != null && (
        <p className="estimate">
          {estimate.isFetching && !est ? t("Calculating…")
            : est?.distanceKm != null ? <>{t("{km} km · {min} min", { km: est.distanceKm, min: est.durationMin })} · <b>{priceRange(est.priceMin, est.priceMax)}</b> <span className="muted">({est.tariff}{est.discountPercent ? `, −${est.discountPercent}%` : ""})</span></>
            : t("No route (routing unavailable)")}
        </p>
      )}

      {/* route + the 3 nearest free cars that meet the ticked special requests; ★ = the car that would be assigned */}
      <section className="order-cars">
        <OrderMap pickup={pickupPoint} destination={destination.lat != null ? [destination.lat, destination.lng!] : null} stops={stopPoints}
          route={est?.shape ?? null} picking={picking} places={mapPlaces}
          onPick={p => { formMapClick.current = true; onMapPick(p); }} cars={showCars ? shownCars : []} likely={showCars ? shownCars.find(c => c.feedId === likely?.feedId) ?? null : null} />
        {showCars && !pickupPoint && <p className="muted small">{t("Enter the pickup to see the nearest free cars.")}</p>}
        {showCars && pickupPoint && suggestion.data && (
          <p className={`suggest-line small${likely ? "" : " warn"}`}>
            {likely ? <>★ <b>{likely.title}</b> · {suggestionReason(suggestion.data)}{likely.etaMin != null ? ` · ${t("{n} min", { n: likely.etaMin })}` : ""}</>
              : suggestionReason(suggestion.data)}
          </p>
        )}
        {showCars && pickupPoint && cars.data && (shownCars.length === 0
          ? <p className="warn small">{wantedNames.length ? t("No free car with {requests} right now.", { requests: wantedNames.join(", ") }) : t("No free car right now.")}</p>
          : <ol className="likely-list">
              {shownCars.map(c => (
                <li key={c.feedId} className={c.feedId === likely?.feedId ? "likely" : ""}>
                  <span className="eta">{c.etaMin != null ? t("{n} min", { n: c.etaMin }) : "–"}</span>
                  <span><b>{c.feedId === likely?.feedId ? "★ " : ""}{c.title}</b> · {c.vehicle.registration} · {c.driver?.name ?? <span className="warn">{t("no driver")}</span>}</span>
                  <span className="muted small">{c.byRoad ? t("{km} km", { km: c.distanceKm }) : t("{km} km air", { km: c.distanceKm })}</span>
                </li>
              ))}
            </ol>)}
        {showCars && pickupPoint && wantedNames.length > 0 && shownCars.length > 0 &&
          <p className="muted small">{t("Only cars with: {requests}", { requests: wantedNames.join(", ") })}</p>}
      </section>

      {/* less used fields under the map, so the whole form fits on screen without scrolling */}
      <section className="order-extra">
      {compact && pickupTimeField}
      {compact && tariffRow}

      {byType.length > 0 && (
        <fieldset className="requests" data-field="requests">
          <legend>{t("Special requests")}</legend>
          {byType.map(([type, list]) => (
            <div key={type} className={`request-group ${type === "Driver" ? "driver" : "vehicle"}`}>
              <span className="request-type">{t(type)}</span>
              {list.map(c => (
                <label key={c.id} className="check" title={c.description ?? undefined}>
                  <input type="checkbox" checked={categoryIds.includes(c.id)}
                    onChange={e => setCategoryIds(ids => e.target.checked ? [...ids, c.id] : ids.filter(x => x !== c.id))} />
                  {c.name}
                </label>
              ))}
            </div>
          ))}
        </fieldset>
      )}
      </section>
      </aside>

      <div className="order-fields">
      {!compact && pickupTimeField}
      <div className="tab-stop" data-field="pickup">
      <AddressInput label={t("Pickup")} value={pickup} onChange={setPickup} required
        onPickOnMap={pickFor(setPickup)} picking={picking} />
      </div>
      <AreaFields located={pickupPoint != null} zone={zone} stand={stand}
        onZone={id => setZone({ id, manual: true })} onStand={id => setStand({ id, manual: true })}
        onReset={() => {
          setZone({ id: located.data?.zoneId ?? null, manual: false });
          setStand({ id: located.data?.standId ?? null, manual: false });
        }} />
      {/* stops and destination are one keyboard stop: Tab goes 1 → 2 → destination */}
      <div className="tab-stop" data-field="destination">
      {stops.length > 0 && (
        <div className="stops">
          <span className="stops-label">{t("Stops on the way")}</span>
          {stops.map((s, i) => (
            <AddressInput key={i} label={t("Stop {n}", { n: i + 1 })} stopNumber={i + 1} value={s} onChange={setStop(i)}
              autoFocus={i === newStop} onPickOnMap={pickFor(setStop(i))} picking={picking}
              onRemove={() => { setStops(list => list.filter((_, j) => j !== i)); setNewStop(-1); }} />
          ))}
        </div>
      )}
      <AddressInput label={t("Destination")} value={destination} onChange={setDestination}
        onPickOnMap={pickFor(setDestination)} picking={picking}
        labelExtra={stops.length < MAX_STOPS && (
          <button type="button" className="add-stop" onClick={() => { setNewStop(stops.length); setStops(list => [...list, emptyAddr]); }}>
            {t("+ Add stop")}
          </button>
        )} />
      </div>

      <div className="field" data-field="note">
        <label htmlFor="note">{t("Note for the driver")}</label>
        <textarea id="note" rows={2} value={note} onChange={e => setNote(e.target.value)} />
      </div>

      {/* external partner companies; the caller's company is picked by the phone lookup */}
      <div className="tab-stop" data-field="company">
      <CompanyInput companies={partners.data ?? []} selectedId={companyId} selectedName={companyName} onChoose={chooseCompany} />
      </div>
      {selectedCompany && (selectedCompany.notes || selectedCompany.signatureRequired || selectedCompany.delayedPayment || selectedCompany.discountPercent) && (
        <div className="company-info">
          {selectedCompany.signatureRequired && <span className="chip">{t("Signature")}</span>}
          {selectedCompany.delayedPayment && <span className="chip">{t("Invoice")}</span>}
          {selectedCompany.discountPercent ? <span className="chip">−{selectedCompany.discountPercent}%</span> : null}
          {selectedCompany.notes && <p className="small">{selectedCompany.notes}</p>}
        </div>
      )}

      {!compact && tariffRow}

      {error && <p className="error" role="alert">{error}</p>}
      <div className="actions">
        <button className="primary" disabled={saving} data-field="submit">{saving ? t("Saving…") : ride ? t("Save changes") : t("Order ride")}</button>
        <button type="button" onClick={onClose}>{t("Cancel")}</button>
      </div>
      </div>
      </div>
    </form>
  );
}

function groupByType(list: Category[]): [string, Category[]][] {
  const map = new Map<string, Category[]>();
  for (const c of list) map.set(c.type, [...(map.get(c.type) ?? []), c]);
  return [...map.entries()];
}

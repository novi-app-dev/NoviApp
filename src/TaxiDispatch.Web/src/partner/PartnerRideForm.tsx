import { useMemo, useState, type FormEvent } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import { usePrebookSetting } from "../api/hooks";
import { MAIL_LANGUAGES, MAX_STOPS, type Estimate, type MailLanguage } from "../api/types";
import { AddressInput, emptyAddr, type Addr } from "../components/AddressInput";
import { fromLocalInput, priceRange, toLocalInput } from "../format";
import { t } from "../i18n";
import { usePartnerCategories, type PartnerMe, type PartnerRide } from "./api";
import { RideMap } from "../components/RideMap";
import type { LatLng } from "../components/DispatchMap";
import { point } from "./api";

const addr = (text: string | null, lat: number | null, lng: number | null): Addr => ({ text: text ?? "", lat, lng });

/** New ride (ride = null) or edit of an ordered ride. Tariff, payment and discount always come from the company. */
export function PartnerRideForm({ me, ride, onDone, onCancel }: {
  me: PartnerMe; ride: PartnerRide | null; onDone: (message: string) => void; onCancel: () => void;
}) {
  const qc = useQueryClient();
  const categories = usePartnerCategories(true);
  const prebook = usePrebookSetting();
  const [pickup, setPickup] = useState<Addr>(ride ? addr(ride.pickupAddress, ride.pickupLat, ride.pickupLng) : addr(me.companyAddress, null, null));
  const [destination, setDestination] = useState<Addr>(ride ? addr(ride.destinationAddress, ride.destinationLat, ride.destinationLng) : emptyAddr);
  const [stops, setStops] = useState<Addr[]>(ride?.stops.map(s => addr(s.address, s.lat, s.lng)) ?? []);
  const [pickupAt, setPickupAt] = useState(toLocalInput(ride?.pickupAt ?? null));
  const [alert, setAlert] = useState<number | null>(ride?.prebookAlertMinutes ?? null);
  const [name, setName] = useState(ride?.passengerName ?? "");
  const [phone, setPhone] = useState(ride?.passengerPhone ?? "");
  const [passengers, setPassengers] = useState(ride?.passengers ?? 1);
  const [note, setNote] = useState(ride?.note ?? "");
  const [mailLanguage, setMailLanguage] = useState<MailLanguage | null>(ride?.mailLanguage ?? null);
  const [cats, setCats] = useState<number[]>(ride?.categoryIds ?? me.categoryIds);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  // price with the company's tariff once every point is located
  const points = [pickup, ...stops, destination];
  const located = destination.text.trim() !== "" && points.every(p => p.lat != null);
  const estimate = useQuery({
    queryKey: ["partner", "estimate", points.map(p => `${p.lat},${p.lng}`).join(";")],
    enabled: located,
    staleTime: 60000,
    queryFn: () => api<Estimate>("/api/partner/estimate", {
      method: "POST",
      body: { pickupLat: pickup.lat, pickupLng: pickup.lng, destinationLat: destination.lat, destinationLng: destination.lng,
        stops: stops.map(s => ({ lat: s.lat, lng: s.lng })) },
    }),
  });

  const groups = useMemo(() => {
    const byType = new Map<string, NonNullable<typeof categories.data>>();
    for (const c of categories.data ?? []) byType.set(c.type, [...(byType.get(c.type) ?? []), c]);
    return [...byType.entries()];
  }, [categories.data]);

  async function submit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError("");
    const body = {
      pickupAddress: pickup.text.trim(), pickupLat: pickup.lat, pickupLng: pickup.lng,
      destinationAddress: destination.text.trim() || null, destinationLat: destination.lat, destinationLng: destination.lng,
      stops: stops.filter(s => s.text.trim()).map(s => ({ address: s.text.trim(), lat: s.lat, lng: s.lng })),
      pickupAt: fromLocalInput(pickupAt), prebookAlertMinutes: pickupAt ? alert : null,
      passengerName: name.trim() || null, passengerPhone: phone.trim() || null, passengers, note: note.trim() || null,
      categoryIds: cats, mailLanguage,
    };
    try {
      if (ride) await api(`/api/partner/rides/${ride.id}`, { method: "PUT", body });
      else await api("/api/partner/rides", { method: "POST", body });
      await qc.invalidateQueries({ queryKey: ["partner", "rides"] });
      onDone(ride ? t("Ride #{id} saved", { id: ride.id }) : t("Ride ordered"));
    } catch (err) {
      setError((err as Error).message);
    } finally {
      setBusy(false);
    }
  }

  const toggle = (id: number) => setCats(c => (c.includes(id) ? c.filter(x => x !== id) : [...c, id]));

  return (
    <form className="panel partner-form" onSubmit={submit}>
      <h2>{ride ? t("Edit ride #{id}", { id: ride.id }) : t("Order a taxi")}</h2>
      <div className="ride-view partner-form-grid">
        <div className="partner-form-fields">
          <AddressInput label={t("Pickup")} value={pickup} onChange={setPickup} required autoFocus />
          {stops.map((s, i) => (
            <AddressInput key={i} label={t("Stop {n}", { n: i + 1 })} stopNumber={i + 1} value={s}
              onChange={a => setStops(st => st.map((x, j) => (j === i ? a : x)))}
              onRemove={() => setStops(st => st.filter((_, j) => j !== i))} />
          ))}
          <AddressInput label={t("Destination")} value={destination} onChange={setDestination} required={stops.length > 0}
            labelExtra={stops.length < MAX_STOPS && (
              <button type="button" className="link" onClick={() => setStops(s => [...s, emptyAddr])}>{t("+ Add stop")}</button>
            )} />
          <div className="partner-row">
            <label className="partner-field">
              <span>{t("Pickup time")} <span className="muted small">· {t("Empty = as soon as possible")}</span></span>
              <input type="datetime-local" value={pickupAt} onChange={e => {
                setPickupAt(e.target.value);
                if (e.target.value && alert == null) setAlert(prebook.data?.defaultMinutes ?? 15);
              }} />
            </label>
            {pickupAt && (
              <label className="partner-field narrow">{t("Send ahead")}
                <select value={alert ?? ""} onChange={e => setAlert(Number(e.target.value))}>
                  {(prebook.data?.options ?? [15, 30, 45, 60]).map(m => <option key={m} value={m}>{t("{n} min", { n: m })}</option>)}
                </select>
              </label>
            )}
          </div>
          <div className="partner-row">
            <label className="partner-field">{t("Passenger")}<input value={name} onChange={e => setName(e.target.value)} maxLength={200} /></label>
            <label className="partner-field">{t("Passenger phone")}<input value={phone} onChange={e => setPhone(e.target.value)} maxLength={30} inputMode="tel" /></label>
            {me.companyHasEmail && (
              <label className="partner-field narrow" title={t("Language of the ride email to the company")}>{t("Email")}
                <select value={mailLanguage ?? me.mailLanguage ?? "sl"} onChange={e => setMailLanguage(e.target.value as MailLanguage)}>
                  {MAIL_LANGUAGES.map(l => <option key={l} value={l}>{l.toUpperCase()}</option>)}
                </select>
              </label>
            )}
            <label className="partner-field narrow">{t("Passengers")}
              <input type="number" min={1} max={20} value={passengers} onChange={e => setPassengers(Math.max(1, Number(e.target.value) || 1))} />
            </label>
          </div>
          <label className="partner-field">{t("Note for the driver")}<textarea value={note} onChange={e => setNote(e.target.value)} rows={2} /></label>
        </div>
        <aside className="ride-view-side">
          <RideMap pickup={point(pickup.lat, pickup.lng)} destination={point(destination.lat, destination.lng)}
            stops={stops.map(s => point(s.lat, s.lng)).filter((p): p is LatLng => p != null)} />
          {located && (
            <p className="muted small">
              {estimate.data?.distanceKm != null
                ? t("About {km} km · {price}", { km: estimate.data.distanceKm.toFixed(1), price: priceRange(estimate.data.priceMin, estimate.data.priceMax) })
                : estimate.isFetching ? t("Calculating price…") : null}
            </p>
          )}
          {groups.length > 0 && (
            // same boxes as the call center's order form (driver blue, vehicle green), under the map like there
            <fieldset className="requests">
              <legend>{t("Special requests")}</legend>
              {groups.map(([type, list]) => (
                <div key={type} className={`request-group ${type === "Driver" ? "driver" : "vehicle"}`}>
                  <span className="request-type">{t(type)}</span>
                  {list.map(c => (
                    <label key={c.id} className="check" title={c.description ?? undefined}>
                      <input type="checkbox" checked={cats.includes(c.id)} onChange={() => toggle(c.id)} />
                      {c.name}
                    </label>
                  ))}
                </div>
              ))}
            </fieldset>
          )}
        </aside>
      </div>
      {error && <p className="error" role="alert">{error}</p>}
      <div className="partner-actions">
        <button type="button" onClick={onCancel} disabled={busy}>{t("Close")}</button>
        <button className="primary" disabled={busy}>{busy ? t("Saving…") : ride ? t("Save") : t("Order")}</button>
      </div>
    </form>
  );
}

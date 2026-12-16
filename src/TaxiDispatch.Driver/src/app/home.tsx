import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useKeepAwake } from "expo-keep-awake";
import { router } from "expo-router";
import { useEffect, useMemo, useState } from "react";
import { Alert, AppState, Modal, Pressable, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import {
  api, post, session, type Earnings, type HeatMap, type Message, type Offer, type Ride, type Route, type Shift, type StandPlace,
} from "../api";
import DestinationPicker from "../components/DestinationPicker";
import FinishSheet from "../components/FinishSheet";
import Map, { type HeatShape, type Pin } from "../components/Map";
import OfferCard from "../components/OfferCard";
import RidePanel from "../components/RidePanel";
import { Button, Row, Sheet, colours, styles, Text } from "../components/ui";
import { useAppSettings } from "../settings";
import { hexCorners, isoDay, money, routePoints } from "../format";
import { t } from "../i18n";
import { connectLive, onLiveState, onOffer } from "../live";
import { lastPosition, onPosition, startTracking, stopTracking } from "../location";

// Home: full-screen map, status on top, one big action at the bottom (Uber / Bolt / DiDi). The bottom shows, in order:
// an offer → the current ride → Go online / Go offline + Street ride.

const ONLINE_POLL = 5000;

/** 🔥 heat map shown: remembered while the app runs (like "Nearest first"). */
let heatShown = false;

export default function Home() {
  useKeepAwake();
  const qc = useQueryClient();
  const [me, setMe] = useState(lastPosition);
  const [live, setLive] = useState(false);
  const [busy, setBusy] = useState(false);
  const [finishing, setFinishing] = useState(false);
  const [finishError, setFinishError] = useState<string | null>(null);
  const [summary, setSummary] = useState<Ride | null>(null);
  const [picking, setPicking] = useState(false);
  const [pickError, setPickError] = useState<string | null>(null);
  const [recenter, setRecenter] = useState(0);
  const [sheetHeight, setSheetHeight] = useState(0);

  useEffect(() => onPosition(setMe), []);
  useEffect(() => onLiveState(setLive), []);
  useEffect(() => { connectLive(); startTracking().catch(() => {}); }, []);
  useEffect(() => onOffer(() => qc.invalidateQueries({ queryKey: ["offers"] })), [qc]);
  useEffect(() => {
    const sub = AppState.addEventListener("change", s => { if (s === "active") qc.invalidateQueries(); });
    return () => sub.remove();
  }, [qc]);

  const shift = useQuery({ queryKey: ["shift"], queryFn: () => api<Shift | undefined>("/api/driver/shift").then(s => s ?? null), refetchInterval: 30000 });
  const offers = useQuery({ queryKey: ["offers"], queryFn: () => api<Offer[]>("/api/driver/offers"), refetchInterval: live ? 20000 : ONLINE_POLL });
  const rides = useQuery({ queryKey: ["rides", "current"], queryFn: () => api<Ride[]>("/api/driver/rides/current"), refetchInterval: live ? 30000 : 10000 });
  const today = isoDay(new Date());
  const earnings = useQuery({ queryKey: ["rides", "earnings", today], queryFn: () => api<Earnings>(`/api/driver/earnings?from=${today}&to=${today}`), refetchInterval: 120000 });
  const settings = useAppSettings();
  const [heatOn, setHeatOn] = useState(heatShown);
  const toggleHeat = () => { heatShown = !heatOn; setHeatOn(heatShown); };
  const heatWanted = settings.heatMap && heatOn;
  const heatMap = useQuery({
    queryKey: ["heatmap"], queryFn: () => api<HeatMap>("/api/driver/heatmap"),
    enabled: heatWanted, refetchInterval: 120000, staleTime: 60000,
  });
  const heat = useMemo<HeatShape[] | null>(() => heatWanted && heatMap.data
    ? heatMap.data.cells.map(c => ({ corners: hexCorners(c.lat, c.lng, heatMap.data.cellMeters, heatMap.data.refLat), level: c.level }))
    : null, [heatWanted, heatMap.data]);
  const stand = useQuery({ queryKey: ["stand"], queryFn: () => api<StandPlace | undefined>("/api/driver/stand").then(s => s ?? null), refetchInterval: 15000 });
  const messages = useQuery({ queryKey: ["messages"], queryFn: () => api<Message[]>("/api/driver/messages?limit=50"), refetchInterval: live ? 60000 : 15000 });

  // the shift ended (dispatcher's "End shift" or timeout): stop reporting, back to the car login
  useEffect(() => {
    if (shift.data === null) { stopTracking().catch(() => {}); router.replace("/car"); }
  }, [shift.data]);

  const offer = offers.data?.[0] ?? null;
  const ride = useMemo(() => {
    const list = rides.data ?? [];
    return list.find(r => r.status === "PickedUp") ?? list[0] ?? null;
  }, [rides.data]);
  const online = !!shift.data && !shift.data.pauseStartedAt;
  const unread = (messages.data ?? []).filter(m => m.direction === "ToDriver" && !m.readAt).length;

  // route: car → pickup (offer / to the customer), car → stops → destination (on board); car rounded to ~100 m
  const car = me ? { lat: Math.round(me.lat * 1000) / 1000, lng: Math.round(me.lng * 1000) / 1000 } : null;
  const points = offer ? routePoints([car, { lat: offer.pickupLat, lng: offer.pickupLng }])
    : ride?.status === "PickedUp" ? routePoints([car, ...ride.stops, { lat: ride.destinationLat, lng: ride.destinationLng }])
    : ride ? routePoints([car, { lat: ride.pickupLat, lng: ride.pickupLng }])
    : null;
  const route = useQuery({
    queryKey: ["route", points], enabled: !!points, staleTime: 60000, retry: false,
    queryFn: () => api<Route>(`/api/driver/route?points=${encodeURIComponent(points!)}`),
  });

  const pins: Pin[] = useMemo(() => {
    const target = offer ?? ride;
    if (!target) return [];
    const list: Pin[] = [];
    if (target.pickupLat != null && target.pickupLng != null && !(ride && ride.status === "PickedUp" && !offer))
      list.push({ lat: target.pickupLat, lng: target.pickupLng, label: "A", colour: colours.green });
    target.stops.forEach((s, i) => { if (s.lat != null && s.lng != null) list.push({ lat: s.lat, lng: s.lng, label: String(i + 1), colour: "#7c3aed" }); });
    if (target.destinationLat != null && target.destinationLng != null)
      list.push({ lat: target.destinationLat, lng: target.destinationLng, label: "B", colour: colours.red });
    return list;
  }, [offer, ride]);
  const fitKey = offer ? `offer-${offer.id}` : ride ? `ride-${ride.id}-${ride.status}` : undefined;

  async function step(f: () => Promise<unknown>) {
    setBusy(true);
    try {
      await f();
    } catch (e) {
      Alert.alert((e as Error).message);
    } finally {
      setBusy(false);
      qc.invalidateQueries({ queryKey: ["offers"] });
      qc.invalidateQueries({ queryKey: ["rides"] });
      qc.invalidateQueries({ queryKey: ["shift"] });
    }
  }

  const toggleOnline = () => step(() => post(online ? "/api/driver/pause" : "/api/driver/resume"));
  const streetRide = () => Alert.alert(t("+ Street ride"), t("Start a ride for a customer from the street?"), [
    { text: t("Cancel"), style: "cancel" },
    { text: t("Start"), onPress: () => step(() => post("/api/driver/rides/street", me ? { lat: Number(me.lat.toFixed(6)), lng: Number(me.lng.toFixed(6)) } : {})) },
  ]);

  async function setDestination(p: { address: string; lat: number; lng: number }) {
    if (!ride) return;
    setBusy(true);
    setPickError(null);
    try {
      await post(`/api/driver/rides/${ride.id}/destination`, { address: p.address, lat: Number(p.lat.toFixed(6)), lng: Number(p.lng.toFixed(6)) });
      setPicking(false);
    } catch (e) {
      setPickError((e as Error).message);
    } finally {
      setBusy(false);
      qc.invalidateQueries({ queryKey: ["rides"] });
    }
  }

  async function finish(price: number, paymentTypeId: number | null) {
    if (!ride) return;
    setBusy(true);
    setFinishError(null);
    try {
      const done = await post<Ride>(`/api/driver/rides/${ride.id}/finish`, { finalPrice: price, paymentTypeId });
      setFinishing(false);
      setSummary(done);
    } catch (e) {
      setFinishError((e as Error).message);
    } finally {
      setBusy(false);
      qc.invalidateQueries({ queryKey: ["rides"] });
    }
  }

  return (
    <View style={{ flex: 1, backgroundColor: colours.bg }}>
      {/* fit only once the panel is measured, so the pins land above it */}
      <Map me={me} pins={pins} line={route.data?.shape ?? null} fitKey={sheetHeight ? fitKey : undefined} recenter={recenter}
        bottom={sheetHeight} heat={heat} />

      <SafeAreaView edges={["top"]} style={{ position: "absolute", top: 0, left: 0, right: 0 }} pointerEvents="box-none">
        <View style={{ flexDirection: "row", alignItems: "center", gap: 8, padding: 12 }} pointerEvents="box-none">
          <Pressable onPress={() => router.push("/menu")} style={round}>
            <Text style={{ fontSize: 22 }}>☰</Text>
            {unread > 0 && <View style={badge}><Text style={{ color: colours.white, fontSize: 11, fontWeight: "800" }}>{unread}</Text></View>}
          </Pressable>
          <View style={[pill, { backgroundColor: online ? colours.green : colours.dark, flex: 1 }]}>
            <View style={{ width: 8, height: 8, borderRadius: 4, backgroundColor: live ? "#86efac" : "#fbbf24" }} />
            <Text style={{ color: colours.white, fontWeight: "800", fontSize: 15 }} numberOfLines={1}>
              {online ? t("You are online") : t("You are offline")}{shift.data?.vehicle ? ` · ${shift.data.vehicle}` : ""}
            </Text>
          </View>
          <Pressable onPress={() => router.push("/earnings")} style={[pill, { backgroundColor: colours.surface }]}>
            <Text style={{ fontWeight: "800", fontSize: 15 }}>{money(earnings.data?.earned ?? 0, session.lang)}</Text>
          </Pressable>
        </View>
        {stand.data && !ride && (
          <View style={{ alignItems: "center" }} pointerEvents="box-none">
            <Pressable onPress={() => settings.showStands && router.push("/stands")} style={[pill, { backgroundColor: "#7c3aed" }]}>
              <Text style={{ color: colours.white, fontWeight: "700" }}>🅿 {t("Stand {stand} · {n}.", { stand: stand.data.stand, n: stand.data.position })} / {stand.data.cars}</Text>
            </Pressable>
          </View>
        )}
        {heatWanted && heatMap.data && (
          <View style={{ alignItems: "center", marginTop: 6 }} pointerEvents="none">
            <View style={[pill, { backgroundColor: colours.surface, height: 34 }]}>
              <Text style={{ fontWeight: "700" }}>🔥 {t("Busy areas")} · {t("updated {time}", {
                time: new Date(heatMap.data.at).toLocaleTimeString(session.lang, { hour: "2-digit", minute: "2-digit" }) })}</Text>
              {["#fde68a", "#fb923c", "#dc2626"].map(c => <View key={c} style={{ width: 14, height: 14, borderRadius: 3, backgroundColor: c }} />)}
            </View>
          </View>
        )}
      </SafeAreaView>

      <View style={{ position: "absolute", left: 0, right: 0, bottom: 0 }} pointerEvents="box-none"
        onLayout={e => setSheetHeight(Math.round(e.nativeEvent.layout.height))}>
      <View style={{ flexDirection: "row", justifyContent: "space-between", marginHorizontal: 14, marginBottom: 12 }} pointerEvents="box-none">
        <View style={{ flexDirection: "row", gap: 10 }} pointerEvents="box-none">
          {(settings.showStands || settings.showZones) && (
            <Pressable onPress={() => router.push(settings.showStands ? "/stands" : { pathname: "/stands", params: { kind: "zones" } })} style={round}>
              <Text style={{ fontSize: 20 }}>🅿</Text>
            </Pressable>
          )}
          {settings.heatMap && (
            <Pressable onPress={toggleHeat} style={[round, heatOn && { backgroundColor: "#fb923c" }]}>
              <Text style={{ fontSize: 20 }}>🔥</Text>
            </Pressable>
          )}
        </View>
        <Pressable onPress={() => setRecenter(n => n + 1)} style={round}>
          <Text style={{ fontSize: 20 }}>◎</Text>
        </Pressable>
      </View>

      {offer ? (
        <OfferCard offer={offer} toPickup={route.data ?? null} busy={busy}
          onAccept={() => step(() => post(`/api/driver/offers/${offer.id}/accept`))}
          onDecline={() => step(() => post(`/api/driver/offers/${offer.id}/decline`))} />
      ) : ride ? (
        <RidePanel ride={ride} route={route.data ?? null} busy={busy}
          onArrived={() => step(() => post(`/api/driver/rides/${ride.id}/arrived`))}
          onStart={() => step(() => post(`/api/driver/rides/${ride.id}/start`))}
          onEnd={() => { setFinishError(null); setFinishing(true); }}
          onNoShow={() => step(() => post(`/api/driver/rides/${ride.id}/no-show`))}
          onDestination={() => { setPickError(null); setPicking(true); }} />
      ) : (
        <Sheet>
          <Text style={[styles.muted, { textAlign: "center", fontSize: 15 }]}>{online ? t("Waiting for rides") : t("You are offline")}</Text>
          <Button title={online ? t("Go offline") : t("Go online")} onPress={toggleOnline} busy={busy} big
            colour={online ? colours.dark : colours.green} />
          {online && <Button title={t("+ Street ride")} onPress={streetRide} outline disabled={busy} />}
        </Sheet>
      )}
      </View>

      {picking && ride && (
        <DestinationPicker busy={busy} error={pickError} onPick={setDestination} onClose={() => setPicking(false)} />
      )}

      {finishing && ride && (
        <FinishSheet ride={ride} busy={busy} error={finishError} onFinish={finish} onClose={() => setFinishing(false)} />
      )}

      {summary && (
        <Modal visible transparent animationType="fade" onRequestClose={() => setSummary(null)}>
          <View style={{ flex: 1, backgroundColor: "rgba(0,0,0,.45)", justifyContent: "center", padding: 24 }}>
            <View style={{ backgroundColor: colours.surface, borderRadius: 20, padding: 20, gap: 6 }}>
              <Text style={[styles.h1, { textAlign: "center", marginBottom: 8 }]}>✅ {t("Ride finished")}</Text>
              <Row label={t("Price")} value={money(summary.finalPrice, session.lang)} strong />
              {summary.paymentType && <Row label={t("Payment")} value={summary.paymentType} />}
              {summary.commissionAmount != null && summary.commissionAmount > 0 && (
                <Row label={t("Commission")} value={money(summary.commissionAmount, session.lang)} />
              )}
              <Row label={t("Earned today")} value={money((earnings.data?.earned ?? 0), session.lang)} />
              <Button title={t("OK")} onPress={() => { setSummary(null); qc.invalidateQueries(); }} style={{ marginTop: 12 }} big />
            </View>
          </View>
        </Modal>
      )}
    </View>
  );
}

const round = {
  width: 48, height: 48, borderRadius: 24, backgroundColor: colours.surface, alignItems: "center", justifyContent: "center",
  elevation: 6, shadowColor: "#000", shadowOpacity: 0.2, shadowRadius: 6,
} as const;
const pill = {
  flexDirection: "row", alignItems: "center", gap: 8, height: 44, borderRadius: 22, paddingHorizontal: 16, elevation: 6,
  shadowColor: "#000", shadowOpacity: 0.2, shadowRadius: 6,
} as const;
const badge = {
  position: "absolute", top: -2, right: -2, minWidth: 20, height: 20, borderRadius: 10, backgroundColor: colours.red,
  alignItems: "center", justifyContent: "center", paddingHorizontal: 4,
} as const;

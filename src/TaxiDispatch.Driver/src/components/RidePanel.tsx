import { router } from "expo-router";
import { useEffect, useState } from "react";
import { Alert, Linking, Pressable, View } from "react-native";
import { saveSession, session, type Ride, type Route } from "../api";
import { clock, navigationUrl, noShowAllowed, priceRange } from "../format";
import { dateTime, t } from "../i18n";
import { Button, Sheet, SwipeButton, colours, styles, Text } from "./ui";

// The accepted ride: to the customer (Navigate / Call / Message, swipe Arrived) → waiting (timer, No-show after 5 min,
// swipe Start) → on the way (Navigate to the destination, swipe End → price sheet).

export default function RidePanel({ ride, route, busy, onArrived, onStart, onEnd, onNoShow, onDestination }: {
  ride: Ride; route: Route | null; busy: boolean;
  onArrived: () => void; onStart: () => void; onEnd: () => void; onNoShow: () => void; onDestination: () => void;
}) {
  const [now, setNow] = useState(Date.now());
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(timer);
  }, []);

  const onBoard = ride.status === "PickedUp";
  const waiting = !onBoard && !!ride.arrivedAt;
  const target = onBoard
    ? (ride.stops.find(s => s.lat != null) ?? (ride.destinationLat != null ? { lat: ride.destinationLat, lng: ride.destinationLng } : null))
    : { lat: ride.pickupLat, lng: ride.pickupLng };
  const title = onBoard ? t("On the way to the destination") : waiting ? t("Waiting for the customer") : t("To the customer");
  const price = priceRange(ride.estimatedPriceMin, ride.estimatedPriceMax, session.lang);

  async function navigate() {
    if (target?.lat == null || target.lng == null) return;
    const go = (app: "google" | "waze") => Linking.openURL(navigationUrl(app, target.lat!, target.lng!)).catch(() => {});
    if (session.nav) return go(session.nav);
    Alert.alert(t("Which navigation app?"), undefined, [
      { text: t("Google Maps"), onPress: () => { saveSession({ nav: "google" }); go("google"); } },
      { text: t("Waze"), onPress: () => { saveSession({ nav: "waze" }); go("waze"); } },
      { text: t("Cancel"), style: "cancel" },
    ]);
  }

  return (
    <Sheet>
      <View style={{ flexDirection: "row", justifyContent: "space-between", alignItems: "baseline" }}>
        <Text style={[styles.h1, { fontSize: 20 }]}>{title}</Text>
        {route && <Text style={{ fontSize: 17, fontWeight: "700", color: colours.primary }}>{route.durationMin} min · {route.distanceKm.toFixed(1)} km</Text>}
      </View>
      {waiting && <Text style={{ fontSize: 16, color: colours.amber, fontWeight: "700" }}>{t("Waiting {time}", { time: clock((now - Date.parse(ride.arrivedAt!)) / 1000) })}</Text>}

      <View style={{ gap: 4 }}>
        {!onBoard && <Text style={{ fontSize: 18, fontWeight: "700" }}>🅰 {ride.pickupAddress}</Text>}
        {ride.stops.map((s, i) => <Text key={i} style={{ fontSize: 15, color: colours.muted }}>{i + 1}. {s.address}</Text>)}
        <View style={{ flexDirection: "row", alignItems: "center", gap: 10 }}>
          <Text style={{ flex: 1, fontSize: onBoard ? 18 : 15, fontWeight: onBoard ? "700" : "400" }}>🅱 {ride.destinationAddress ?? t("No destination")}</Text>
          {onBoard && ride.destinationAddress && (
            <Pressable onPress={onDestination} hitSlop={10}><Text style={{ color: colours.primary, fontSize: 16, fontWeight: "600" }}>{t("Change")}</Text></Pressable>
          )}
        </View>
        {onBoard && !ride.destinationAddress && (
          <Button title={t("+ Add destination")} onPress={onDestination} outline disabled={busy} />
        )}
        {ride.pickupAt && !onBoard && <Text style={styles.muted}>{t("Pre-booked for {time}", { time: dateTime(ride.pickupAt) })}</Text>}
      </View>

      <View style={{ flexDirection: "row", flexWrap: "wrap", gap: 6 }}>
        {ride.passengerName && <Tag text={`👤 ${ride.passengerName}`} />}
        {ride.passengers > 1 && <Tag text={t("{n} passengers", { n: ride.passengers })} />}
        {ride.paymentType && <Tag text={ride.paymentType} />}
        {ride.company && <Tag text={`🏨 ${ride.company}`} />}
        {price && <Tag text={t("Info price {price}", { price })} />}
        {ride.specialRequests.map(r => <Tag key={r} text={r} warn />)}
      </View>
      {ride.note && <Text style={{ fontSize: 15 }}>📝 {ride.note}</Text>}

      <View style={{ flexDirection: "row", gap: 8 }}>
        <Button title={`🧭 ${t("Navigate")}`} onPress={navigate} style={{ flex: 2 }} disabled={target?.lat == null} />
        {ride.passengerPhone && !onBoard && (
          <Button title={`📞 ${t("Call")}`} onPress={() => Linking.openURL(`tel:${ride.passengerPhone}`)} outline style={{ flex: 1 }} />
        )}
        <Button title="✉" onPress={() => router.push({ pathname: "/messages", params: { rideId: String(ride.id) } })} outline style={{ width: 56 }} />
      </View>

      {onBoard ? <SwipeButton title={t("Swipe: End ride")} onSwiped={onEnd} colour={colours.dark} busy={busy} />
        : waiting ? <SwipeButton title={t("Swipe: Start ride")} onSwiped={onStart} colour={colours.green} busy={busy} />
        : <SwipeButton title={t("Swipe: Arrived")} onSwiped={onArrived} colour={colours.primary} busy={busy} />}

      {waiting && noShowAllowed(ride.arrivedAt, now) && (
        <Pressable onPress={() => Alert.alert(t("The customer didn't come?"), undefined, [
          { text: t("Cancel"), style: "cancel" }, { text: t("Report a no-show"), style: "destructive", onPress: onNoShow },
        ])}>
          <Text style={{ textAlign: "center", color: colours.red, fontSize: 16, fontWeight: "600", paddingVertical: 4 }}>{t("No-show")}</Text>
        </Pressable>
      )}
    </Sheet>
  );
}

function Tag({ text, warn }: { text: string; warn?: boolean }) {
  return (
    <View style={{ backgroundColor: warn ? "#fef3c7" : colours.bg, borderRadius: 8, paddingHorizontal: 8, paddingVertical: 4 }}>
      <Text style={{ fontSize: 14, color: warn ? "#92400e" : colours.text }}>{text}</Text>
    </View>
  );
}

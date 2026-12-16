import { setAudioModeAsync, useAudioPlayer } from "expo-audio";
import { useEffect, useState } from "react";
import { Vibration, View } from "react-native";
import type { Offer, Route } from "../api";
import { countdownFraction, priceRange, secondsLeft } from "../format";
import { session } from "../api";
import { dateTime, t } from "../i18n";
import { Button, Sheet, colours, styles, Text } from "./ui";

// The offer: full-width card over the map with a countdown bar, sound + vibration until answered (Uber / Bolt / DiDi).

export default function OfferCard({ offer, toPickup, onAccept, onDecline, busy }: {
  offer: Offer; toPickup: Route | null; onAccept: () => void; onDecline: () => void; busy: boolean;
}) {
  const [now, setNow] = useState(Date.now());
  const player = useAudioPlayer(require("../../assets/offer.wav"));

  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 250);
    return () => clearInterval(timer);
  }, []);

  useEffect(() => {
    setAudioModeAsync({ playsInSilentMode: true, interruptionMode: "doNotMix" }).catch(() => {});
    player.loop = true;
    player.seekTo(0).then(() => player.play()).catch(() => player.play());
    Vibration.vibrate([0, 600, 400, 600], true);
    return () => {
      Vibration.cancel();
      try { player.pause(); } catch { /* released */ }
    };
  }, [offer.id, player]);

  const left = secondsLeft(offer.expiresAt, now);
  const fraction = countdownFraction(offer.offeredAt, offer.expiresAt, now);
  const lang = session.lang;
  const price = priceRange(offer.estimatedPriceMin, offer.estimatedPriceMax, lang);

  return (
    <Sheet style={{ paddingTop: 0, overflow: "hidden" }}>
      <View style={{ height: 8, marginHorizontal: -16, backgroundColor: colours.line }}>
        <View style={{ height: 8, width: `${fraction * 100}%`, backgroundColor: fraction < 0.3 ? colours.red : colours.green }} />
      </View>
      <View style={{ flexDirection: "row", justifyContent: "space-between", alignItems: "center" }}>
        <Text style={styles.h1}>{t("New ride")}</Text>
        {left != null && <Text style={{ fontSize: 22, fontWeight: "800", color: left <= 10 ? colours.red : colours.text }}>{t("{n} s", { n: left })}</Text>}
      </View>
      {toPickup && (
        <Text style={{ fontSize: 17, fontWeight: "700", color: colours.primary }}>
          {t("{min} min to pickup · {km} km", { min: Math.max(1, toPickup.durationMin), km: toPickup.distanceKm.toFixed(1) })}
        </Text>
      )}
      <View style={{ gap: 6 }}>
        <Text style={{ fontSize: 18, fontWeight: "700" }}>🅰 {offer.pickupAddress}</Text>
        {offer.stops.map((s, i) => <Text key={i} style={{ fontSize: 15, color: colours.muted }}>{i + 1}. {s.address}</Text>)}
        <Text style={{ fontSize: 16 }}>🅱 {offer.destinationAddress ?? t("No destination")}</Text>
      </View>
      <View style={{ flexDirection: "row", flexWrap: "wrap", gap: 8 }}>
        {price && <Chip text={t("Info price {price}", { price })} strong />}
        {offer.paymentType && <Chip text={offer.paymentType} />}
        {offer.routeDistanceKm != null && <Chip text={`${offer.routeDistanceKm.toFixed(1)} km`} />}
        {offer.passengers > 1 && <Chip text={t("{n} passengers", { n: offer.passengers })} />}
        {offer.pickupAt && <Chip text={t("Pre-booked for {time}", { time: dateTime(offer.pickupAt) })} />}
        {offer.specialRequests.map(r => <Chip key={r} text={r} warn />)}
      </View>
      {offer.note && <Text style={{ fontSize: 15 }}>📝 {offer.note}</Text>}
      <View style={{ flexDirection: "row", gap: 12 }}>
        <Button title={t("Decline")} onPress={onDecline} outline colour={colours.red} style={{ flex: 1 }} big disabled={busy} />
        <Button title={t("Accept")} onPress={onAccept} colour={colours.green} style={{ flex: 2 }} big busy={busy} />
      </View>
    </Sheet>
  );
}

function Chip({ text, strong, warn }: { text: string; strong?: boolean; warn?: boolean }) {
  return (
    <View style={{ backgroundColor: warn ? "#fef3c7" : colours.bg, borderRadius: 8, paddingHorizontal: 10, paddingVertical: 5 }}>
      <Text style={{ fontSize: 14, fontWeight: strong ? "700" : "500", color: warn ? "#92400e" : colours.text }}>{text}</Text>
    </View>
  );
}


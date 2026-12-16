import { useQuery } from "@tanstack/react-query";
import { router, useLocalSearchParams } from "expo-router";
import { useEffect, useState } from "react";
import { FlatList, Pressable, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { api, session, type StandQueue } from "../api";
import { byDistance, airKm, kmText } from "../format";
import { lastPosition, onPosition } from "../location";
import { t } from "../i18n";
import { colours, styles, Text } from "../components/ui";
import { useAppSettings } from "../settings";

type Kind = "stands" | "zones";
const KINDS: [Kind, string][] = [["stands", "Stands"], ["zones", "Zones"]];

/** "Nearest first" stays ticked while the app runs (user's request: order by air distance to my position). */
let nearestFirst = false;

// Stands and zones (user's request): every stand / zone with how many free cars are there; tap one to see its line
// in arrival order. Zone lines include the cars waiting on a stand (marked with the stand).
export default function Stands() {
  const start = useLocalSearchParams<{ kind?: string }>().kind;
  const settings = useAppSettings();
  // only the lists the admin left on (admin "Driver app")
  const kinds = KINDS.filter(([k]) => k === "stands" ? settings.showStands : settings.showZones);
  const [chosen, setKind] = useState<Kind>(start === "zones" ? "zones" : "stands");
  const kind = kinds.some(([k]) => k === chosen) ? chosen : kinds[0]?.[0] ?? chosen;
  useEffect(() => { if (!kinds.length && router.canGoBack()) router.back(); }, [kinds.length]);
  const [open, setOpen] = useState<number | null>(null);
  const [nearest, setNearest] = useState(nearestFirst);
  const [here, setHere] = useState(lastPosition);
  useEffect(() => onPosition(p => setHere(p)), []);
  const toggleNearest = () => { nearestFirst = !nearest; setNearest(nearestFirst); };
  const stands = useQuery({ queryKey: [kind], queryFn: () => api<StandQueue[]>(`/api/driver/${kind}`), refetchInterval: 15000, enabled: kinds.length > 0 });
  const total = (stands.data ?? []).reduce((n, s) => n + s.cars.length + (s.busy?.length ?? 0), 0);
  const zones = kind === "zones";

  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: colours.bg }}>
      <View style={{ flexDirection: "row", alignItems: "center", gap: 12, padding: 12, backgroundColor: colours.surface }}>
        <Pressable onPress={() => router.back()} hitSlop={12}><Text style={{ fontSize: 26 }}>‹</Text></Pressable>
        <Text style={[styles.h1, { fontSize: 20, flex: 1 }]}>{t(zones ? "Zones" : "Stands")}</Text>
        {stands.data && <Text style={styles.muted}>{t("{n} cars", { n: total })}</Text>}
      </View>
      {kinds.length > 1 && <View style={{ flexDirection: "row", backgroundColor: colours.line, borderRadius: 12, padding: 4, margin: 12, marginBottom: 0 }}>
        {kinds.map(([k, label]) => (
          <Pressable key={k} onPress={() => { setKind(k); setOpen(null); }}
            style={{ flex: 1, paddingVertical: 10, borderRadius: 9, backgroundColor: kind === k ? colours.surface : "transparent" }}>
            <Text style={{ textAlign: "center", fontWeight: kind === k ? "800" : "500" }}>{t(label)}</Text>
          </Pressable>
        ))}
      </View>}
      <Pressable onPress={toggleNearest} style={{ flexDirection: "row", alignItems: "center", gap: 10, marginHorizontal: 16, marginTop: 12 }}>
        <View style={{ width: 24, height: 24, borderRadius: 6, borderWidth: 2, borderColor: colours.primary,
          backgroundColor: nearest ? colours.primary : colours.surface, alignItems: "center", justifyContent: "center" }}>
          {nearest && <Text style={{ color: colours.onPrimary, fontWeight: "900" }}>✓</Text>}
        </View>
        <Text style={{ fontSize: 16 }}>{t("Nearest first")}</Text>
        {nearest && !here && <Text style={styles.muted}>{t("Your position is not known yet")}</Text>}
      </Pressable>
      <FlatList
        data={nearest && here ? byDistance(stands.data ?? [], here) : stands.data ?? []}
        keyExtractor={s => String(s.standId)}
        contentContainerStyle={{ padding: 12, gap: 10 }}
        refreshing={stands.isFetching && !stands.data}
        onRefresh={() => stands.refetch()}
        ListEmptyComponent={stands.isLoading ? undefined : <Text style={[styles.muted, { textAlign: "center", padding: 24 }]}>{t(zones ? "No zones" : "No stands")}</Text>}
        renderItem={({ item: s }) => {
          const expanded = open === s.standId;
          const busy = zones ? s.busy ?? [] : [];
          const showFree = !zones || settings.zoneFreeCars;
          const showBusy = zones && settings.zoneBusyCars;
          const mine = s.cars.some(c => c.mine) || busy.some(b => b.mine);
          return (
            <View style={{ backgroundColor: colours.surface, borderRadius: 14, overflow: "hidden", borderWidth: mine ? 2 : 0, borderColor: "#7c3aed" }}>
              <Pressable onPress={() => setOpen(expanded ? null : s.standId)}
                style={{ flexDirection: "row", alignItems: "center", gap: 12, padding: 16 }}>
                <Text style={{ fontSize: 22 }}>{zones ? "🗺" : "🅿"}</Text>
                <View style={{ flex: 1 }}>
                  <Text style={{ fontSize: 18, fontWeight: "700" }}>{s.title}</Text>
                  {here && s.center && <Text style={styles.muted}>{kmText(airKm(here, s.center), session.lang)}</Text>}
                </View>
                {showFree && <Count n={s.cars.length} colour="#7c3aed" />}
                {showBusy && <Count n={busy.length} colour="#d97706" />}
                <Text style={{ color: colours.muted, fontSize: 18 }}>{expanded ? "▴" : "▾"}</Text>
              </Pressable>
              {expanded && (
                <View style={{ borderTopWidth: 1, borderColor: colours.line }}>
                  {s.cars.length === 0 && busy.length === 0 && <Text style={[styles.muted, { padding: 16 }]}>{t(zones ? "No cars in this zone" : "No cars at this stand")}</Text>}
                  {s.cars.map(c => (
                    <View key={c.position} style={{ flexDirection: "row", alignItems: "center", gap: 12, paddingVertical: 12, paddingHorizontal: 16,
                      backgroundColor: c.mine ? "#f3e8ff" : undefined, borderTopWidth: c.position > 1 ? 1 : 0, borderColor: colours.line }}>
                      <Text style={{ width: 28, fontSize: 18, fontWeight: "900", color: "#7c3aed" }}>{c.position}.</Text>
                      <View style={{ flex: 1 }}>
                        <Text style={{ fontSize: 16, fontWeight: "700" }}>
                          {c.driver ?? t("Unknown driver")}{c.mine ? ` · ${t("You")}` : ""}
                        </Text>
                        <Text style={styles.muted}>{[t("Car {car}", { car: c.car }), c.driverNumber, c.stand && `🅿 ${c.stand}`].filter(Boolean).join(" · ")}</Text>
                      </View>
                      <Text style={styles.muted}>{t("{n} min", { n: c.waitingMin })}</Text>
                    </View>
                  ))}
                  {busy.map((b, i) => (
                    <View key={`busy-${b.car}`} style={{ flexDirection: "row", alignItems: "center", gap: 12, paddingVertical: 12, paddingHorizontal: 16,
                      backgroundColor: b.mine ? "#fef3c7" : undefined, borderTopWidth: s.cars.length + i > 0 ? 1 : 0, borderColor: colours.line }}>
                      <Text style={{ width: 28, fontSize: 18, color: "#d97706" }}>●</Text>
                      <View style={{ flex: 1 }}>
                        <Text style={{ fontSize: 16, fontWeight: "700" }}>
                          {b.driver ?? t("Unknown driver")}{b.mine ? ` · ${t("You")}` : ""}
                        </Text>
                        <Text style={styles.muted}>{[t("Car {car}", { car: b.car }), b.driverNumber].filter(Boolean).join(" · ")}</Text>
                      </View>
                      <Text style={{ color: "#b45309", fontWeight: "700" }}>{t(b.status === "WithCustomer" ? "Customer in the car" : "To the customer")}</Text>
                    </View>
                  ))}
                </View>
              )}
            </View>
          );
        }}
      />
    </SafeAreaView>
  );
}

/** Count bubble: purple = free cars in line, amber = busy cars (grey when 0). */
function Count({ n, colour }: { n: number; colour: string }) {
  return (
    <View style={{ minWidth: 40, paddingHorizontal: 10, paddingVertical: 6, borderRadius: 20, backgroundColor: n ? colour : "#e5e7eb" }}>
      <Text style={{ textAlign: "center", fontWeight: "800", fontSize: 16, color: n ? colours.white : colours.muted }}>{n}</Text>
    </View>
  );
}

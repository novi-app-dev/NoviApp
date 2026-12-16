import { useQuery, useQueryClient } from "@tanstack/react-query";
import { router } from "expo-router";
import { useState } from "react";
import { Alert, Pressable, ScrollView, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { api, post, saveSession, session, type Me, type Message, type Shift } from "../api";
import { money } from "../format";
import { LANGUAGES, t } from "../i18n";
import { disconnectLive } from "../live";
import { stopTracking } from "../location";
import { Button, colours, styles, Text, type ThemeName } from "../components/ui";
import { installationTheme, ownTheme, setOwnTheme } from "../theme";
import { useAppSettings } from "../settings";

// Menu: messages, earnings, stands, zones, language, End shift, Log out.
const THEMES: ThemeName[] = ["light", "dark", "taxi", "contrast"];
const themeLabel = (k: ThemeName) => t({ light: "Light", dark: "Dark", taxi: "Taxi yellow", contrast: "High contrast" }[k]);

export default function Menu() {
  const qc = useQueryClient();
  const [busy, setBusy] = useState(false);
  const settings = useAppSettings();
  const [, redraw] = useState(0);
  const me = useQuery({ queryKey: ["me"], queryFn: () => api<Me>("/api/driver/me"), staleTime: 300000 });
  const shift = useQuery({ queryKey: ["shift"], queryFn: () => api<Shift | undefined>("/api/driver/shift").then(s => s ?? null) });
  const messages = useQuery({ queryKey: ["messages"], queryFn: () => api<Message[]>("/api/driver/messages?limit=50") });
  const unread = (messages.data ?? []).filter(m => m.direction === "ToDriver" && !m.readAt).length;

  async function endShift(): Promise<boolean> {
    try {
      const done = await post<Shift>("/api/driver/shift/end");
      await stopTracking();
      Alert.alert(t("Shift ended"), t("{rides} rides · {amount}", { rides: done.ridesCompleted ?? 0, amount: money(done.earned ?? 0, session.lang) }));
      return true;
    } catch (e) {
      Alert.alert((e as Error).message);
      return false;
    }
  }

  const confirmEnd = () => Alert.alert(t("End shift"), t("End your shift in car {car}?", { car: shift.data?.vehicle ?? "" }), [
    { text: t("Cancel"), style: "cancel" },
    { text: t("End shift"), style: "destructive", onPress: async () => {
      setBusy(true);
      if (await endShift()) { qc.clear(); router.replace("/car"); }
      setBusy(false);
    } },
  ]);

  const logout = () => Alert.alert(t("Log out"), undefined, [
    { text: t("Cancel"), style: "cancel" },
    { text: t("Log out"), style: "destructive", onPress: async () => {
      setBusy(true);
      if (shift.data) await endShift();
      await stopTracking().catch(() => {});
      await disconnectLive();
      await saveSession({ token: "" });
      qc.clear();
      setBusy(false);
      router.replace("/login");
    } },
  ]);

  async function language(code: string) {
    await saveSession({ lang: code });
    redraw(n => n + 1);
  }

  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: colours.bg }}>
      <View style={{ flexDirection: "row", alignItems: "center", gap: 12, padding: 12, backgroundColor: colours.surface }}>
        <Pressable onPress={() => router.back()} hitSlop={12}><Text style={{ fontSize: 26 }}>‹</Text></Pressable>
        <Text style={[styles.h1, { fontSize: 20 }]}>{t("Menu")}</Text>
      </View>
      <ScrollView contentContainerStyle={{ padding: 16, gap: 12 }}>
        {me.data && (
          <View style={{ gap: 2, marginBottom: 8 }}>
            <Text style={styles.h1}>{me.data.name} {me.data.surname}</Text>
            <Text style={styles.muted}>{[me.data.driverNumber, shift.data?.vehicle && t("Car {car}", { car: shift.data.vehicle })].filter(Boolean).join(" · ")}</Text>
          </View>
        )}
        <Button title={`✉ ${t("Messages")}${unread ? ` (${unread})` : ""}`} onPress={() => router.push("/messages")} outline />
        <Button title={`€ ${t("Earnings")}`} onPress={() => router.push("/earnings")} outline />
        {settings.showStands && <Button title={`🅿 ${t("Stands")}`} onPress={() => router.push("/stands")} outline />}
        {settings.showZones && <Button title={`🗺 ${t("Zones")}`} onPress={() => router.push({ pathname: "/stands", params: { kind: "zones" } })} outline />}
        <Text style={[styles.muted, { marginTop: 8 }]}>{t("Language")}</Text>
        <View style={{ flexDirection: "row", gap: 8 }}>
          {LANGUAGES.map(([code, label]) => (
            <Pressable key={code} onPress={() => language(code)}
              style={{ flex: 1, paddingVertical: 12, borderRadius: 10, backgroundColor: session.lang === code ? colours.primary : colours.surface }}>
              <Text style={{ textAlign: "center", fontWeight: "800", color: session.lang === code ? colours.onPrimary : colours.text }}>{label}</Text>
            </Pressable>
          ))}
        </View>
        <Text style={[styles.muted, { marginTop: 8 }]}>{t("Theme")}</Text>
        <View style={{ flexDirection: "row", flexWrap: "wrap", gap: 8 }}>
          {([[null, t("Default ({name})", { name: themeLabel(installationTheme()) })], ...THEMES.map(k => [k, themeLabel(k)])] as [ThemeName | null, string][])
            .map(([key, label]) => {
              const on = ownTheme() === key;
              return (
                <Pressable key={key ?? "default"} onPress={() => void setOwnTheme(key)}
                  style={{ flexBasis: "47%", flexGrow: 1, paddingVertical: 12, borderRadius: 10, backgroundColor: on ? colours.primary : colours.surface }}>
                  <Text style={{ textAlign: "center", fontWeight: "800", color: on ? colours.onPrimary : colours.text }}>{label}</Text>
                </Pressable>
              );
            })}
        </View>
        <View style={{ height: 16 }} />
        {shift.data && <Button title={t("End shift")} onPress={confirmEnd} colour={colours.dark} busy={busy} />}
        <Button title={t("Log out")} onPress={logout} outline colour={colours.red} disabled={busy} />
      </ScrollView>
    </SafeAreaView>
  );
}

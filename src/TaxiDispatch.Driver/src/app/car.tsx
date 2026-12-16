import * as SecureStore from "expo-secure-store";
import { router } from "expo-router";
import { useEffect, useState } from "react";
import { Alert, KeyboardAvoidingView, Platform, TextInput, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { api, post, saveSession, type Me, type Shift } from "../api";
import { askLocation, setUpNotifications, startTracking } from "../location";
import { t } from "../i18n";
import { Button, colours, styles, Text } from "../components/ui";

/** One id per app install (the shift remembers which phone started it). */
async function deviceId(): Promise<string> {
  let id = await SecureStore.getItemAsync("taxi.device");
  if (!id) {
    id = `${Platform.OS}-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
    await SecureStore.setItemAsync("taxi.device", id);
  }
  return id;
}

// Car login = start of the shift (the driver's default car is prefilled).
export default function Car() {
  const [me, setMe] = useState<Me | null>(null);
  const [vehicle, setVehicle] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    api<Me>("/api/driver/me").then(m => { setMe(m); setVehicle(v => v || m.vehicle || ""); }).catch(() => {});
  }, []);

  async function start() {
    setBusy(true);
    setError(null);
    try {
      const location = await askLocation();
      if (!location.ok) { setError(t("Location permission is needed to work online")); return; }
      if (!location.background) Alert.alert(t("Location permission is needed to work online"),
        t("Allow location \"all the time\" so dispatch sees your car with the screen off."));
      await setUpNotifications().catch(() => {});
      await post<Shift>("/api/driver/shift/start", { vehicle: vehicle.trim(), deviceId: await deviceId() });
      await startTracking();
      router.replace("/home");
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }

  async function logout() {
    await saveSession({ token: "" });
    router.replace("/login");
  }

  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: colours.bg }}>
      <KeyboardAvoidingView behavior={Platform.OS === "ios" ? "padding" : undefined} style={{ flex: 1, justifyContent: "center", padding: 24, gap: 14 }}>
        {me && <Text style={styles.h1}>{t("Hello, {name}", { name: me.name })}</Text>}
        <Text style={{ fontSize: 17, color: colours.muted }}>{t("Log in to your car")}</Text>
        <TextInput style={[styles.input, { fontSize: 26, fontWeight: "800", textAlign: "center" }]} value={vehicle}
          onChangeText={setVehicle} placeholder={t("Car number or plate")} autoCapitalize="characters" autoCorrect={false}
          placeholderTextColor={colours.muted} />
        {error && <Text style={styles.error}>{error}</Text>}
        <Button title={t("Start shift")} onPress={start} busy={busy} disabled={!vehicle.trim()} colour={colours.green} big />
        <View style={{ height: 24 }} />
        <Button title={t("Log out")} onPress={logout} outline colour={colours.muted} />
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}

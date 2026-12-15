import { router } from "expo-router";
import { useEffect, useState } from "react";
import { KeyboardAvoidingView, Platform, Pressable, ScrollView, Text, TextInput, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import Constants from "expo-constants";
import { ApiError, api, cleanServer, loadSession, saveSession, session, type Me } from "../api";
import { LANGUAGES, t } from "../i18n";
import { Button, colours, styles } from "../components/ui";

/** Test builds prefill this (app.json expo.extra.defaultServer = this PC's LAN address); the driver can still change it. */
const defaultServer: string = Constants.expoConfig?.extra?.defaultServer ?? "";

// Phone + password (set by the office in admin Drivers). The server address is asked once (LAN address while testing).
export default function Login() {
  const [phone, setPhone] = useState("");
  const [password, setPassword] = useState("");
  const [server, setServer] = useState("");
  const [showServer, setShowServer] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [, redraw] = useState(0);

  useEffect(() => {
    loadSession().then(s => { const address = s.server || defaultServer; setServer(address); setShowServer(!address); redraw(n => n + 1); });
  }, []);

  async function login() {
    const address = cleanServer(server);
    if (!address) { setShowServer(true); return setError(t("Enter the server address first")); }
    setBusy(true);
    setError(null);
    try {
      await saveSession({ server: address });
      const res = await api<{ token: string; driver: Me }>("/api/driver/login", { body: { phone: phone.trim(), password } });
      await saveSession({ token: res.token });
      router.replace("/car");
    } catch (e) {
      setError(e instanceof ApiError && e.status === 0 ? t("No connection to the server") : (e as Error).message);
    } finally {
      setBusy(false);
    }
  }

  async function language(code: string) {
    await saveSession({ lang: code });
    redraw(n => n + 1);
  }

  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: colours.dark }}>
      <KeyboardAvoidingView behavior={Platform.OS === "ios" ? "padding" : undefined} style={{ flex: 1 }}>
        <ScrollView contentContainerStyle={{ flexGrow: 1, justifyContent: "center", padding: 24, gap: 14 }} keyboardShouldPersistTaps="handled">
          <Text style={{ color: colours.white, fontSize: 34, fontWeight: "900", textAlign: "center" }}>🚕 Taxi Driver</Text>
          <View style={{ flexDirection: "row", justifyContent: "center", gap: 8, marginBottom: 12 }}>
            {LANGUAGES.map(([code, label]) => (
              <Pressable key={code} onPress={() => language(code)}
                style={{ paddingHorizontal: 12, paddingVertical: 6, borderRadius: 8, backgroundColor: session.lang === code ? colours.primary : "#374151" }}>
                <Text style={{ color: colours.white, fontWeight: "700" }}>{label}</Text>
              </Pressable>
            ))}
          </View>
          <TextInput style={styles.input} placeholder={t("Phone number")} value={phone} onChangeText={setPhone}
            keyboardType="phone-pad" autoComplete="tel" placeholderTextColor={colours.muted} />
          <TextInput style={styles.input} placeholder={t("Password")} value={password} onChangeText={setPassword}
            secureTextEntry autoComplete="password" placeholderTextColor={colours.muted} onSubmitEditing={login} />
          {showServer && (
            <TextInput style={styles.input} placeholder={`${t("Server address")} (192.168.1.20:8080)`} value={server}
              onChangeText={setServer} autoCapitalize="none" autoCorrect={false} keyboardType="url" placeholderTextColor={colours.muted} />
          )}
          {error && <Text style={[styles.error, { color: "#fca5a5" }]}>{error}</Text>}
          <Button title={t("Log in")} onPress={login} busy={busy} disabled={!phone || !password} big />
          {!showServer && (
            <Pressable onPress={() => setShowServer(true)}>
              <Text style={{ color: "#9ca3af", textAlign: "center", padding: 8 }}>{t("Server address")}: {server}</Text>
            </Pressable>
          )}
        </ScrollView>
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}

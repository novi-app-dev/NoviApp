import { router } from "expo-router";
import { useEffect, useState } from "react";
import { KeyboardAvoidingView, Platform, Pressable, ScrollView, TextInput, View, Image } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import Constants from "expo-constants";
import { ApiError, api, cleanServer, loadSession, saveSession, session, type Me } from "../api";
import { LANGUAGES, t } from "../i18n";
import { Button, colours, styles, Text } from "../components/ui";
import { effectiveTheme } from "../theme";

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
          <Logo server={server} />
          <Text style={{ color: colours.white, fontSize: 34, fontWeight: "900", textAlign: "center" }}>Taxi Driver</Text>
          <View style={{ flexDirection: "row", justifyContent: "center", gap: 8, marginBottom: 12 }}>
            {LANGUAGES.map(([code, label]) => (
              <Pressable key={code} onPress={() => language(code)}
                style={{ paddingHorizontal: 12, paddingVertical: 6, borderRadius: 8, backgroundColor: session.lang === code ? colours.primary : "#374151" }}>
                <Text style={{ color: session.lang === code ? colours.onPrimary : colours.white, fontWeight: "700" }}>{label}</Text>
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

/**
 * The installation's logo from the server (admin Appearance) when it has its own; the built-in one is an SVG, which
 * React Native can't show, so then the app icon.
 */
function Logo({ server }: { server: string }) {
  const [own, setOwn] = useState<string | null>(null);
  useEffect(() => {
    if (!server) { setOwn(null); return; }
    const base = (/^https?:\/\//.test(server) ? server : `http://${server}`).replace(/\/+$/, "");
    let live = true;
    fetch(`${base}/api/branding`).then(r => r.ok ? r.json() : null)
      .then((b: { hasLogo: boolean; hasDarkLogo?: boolean; logoVersion: string } | null) => {
        if (!live) return;
        // dark theme: the logo for dark backgrounds when one is uploaded
        const dark = effectiveTheme() === "dark" && !!b?.hasDarkLogo;
        setOwn(b?.hasLogo || dark ? `${base}/api/branding/logo?v=${b!.logoVersion}${dark ? "&dark=true" : ""}` : null);
      })
      .catch(() => { if (live) setOwn(null); });
    return () => { live = false; };
  }, [server]);
  return <Image source={own ? { uri: own } : require("../../assets/icon.png")} resizeMode="contain"
    style={{ width: own ? 220 : 96, height: 96, alignSelf: "center", borderRadius: own ? 0 : 20 }} />;
}

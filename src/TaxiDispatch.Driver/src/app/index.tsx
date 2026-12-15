import { router } from "expo-router";
import { useEffect } from "react";
import { ActivityIndicator, View } from "react-native";
import { api, loadSession, type Shift } from "../api";
import { colours } from "../components/ui";

// Start: logged in? car login running? → login / car / home.
export default function Start() {
  useEffect(() => {
    (async () => {
      const s = await loadSession();
      if (!s.token || !s.server) return router.replace("/login");
      try {
        const shift = await api<Shift | undefined>("/api/driver/shift");
        router.replace(shift ? "/home" : "/car");
      } catch {
        router.replace("/login");
      }
    })();
  }, []);

  return (
    <View style={{ flex: 1, alignItems: "center", justifyContent: "center", backgroundColor: colours.dark }}>
      <ActivityIndicator color={colours.white} size="large" />
    </View>
  );
}

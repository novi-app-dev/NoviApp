import "../location"; // defines the background GPS task before anything else runs
import { QueryClientProvider } from "@tanstack/react-query";
import * as Notifications from "expo-notifications";
import { router, Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import { useEffect, useState } from "react";
import { View } from "react-native";
import { SafeAreaProvider } from "react-native-safe-area-context";
import { saveSession, setUnauthorizedHandler } from "../api";
import { disconnectLive, queryClient } from "../live";
import { stopTracking } from "../location";
import { effectiveTheme, loadTheme, useThemeVersion } from "../theme";

Notifications.setNotificationHandler({
  handleNotification: async () => ({ shouldPlaySound: true, shouldSetBadge: false, shouldShowBanner: true, shouldShowList: true }),
});

export default function Layout() {
  const [ready, setReady] = useState(false);
  const themeVersion = useThemeVersion();
  useEffect(() => { loadTheme().finally(() => setReady(true)); }, []);
  useEffect(() => {
    // token expired / driver deactivated: stop reporting and back to the login
    setUnauthorizedHandler(() => {
      saveSession({ token: "" });
      stopTracking().catch(() => {});
      disconnectLive();
      queryClient.clear();
      router.replace("/login");
    });
  }, []);

  if (!ready) return null;
  return (
    <SafeAreaProvider>
      <QueryClientProvider client={queryClient}>
        <StatusBar style={effectiveTheme() === "dark" ? "light" : "dark"} />
        {/* a new theme re-mounts the screens so every colour is read again */}
        <View key={themeVersion} style={{ flex: 1 }}>
          <Stack screenOptions={{ headerShown: false, animation: "fade" }} />
        </View>
      </QueryClientProvider>
    </SafeAreaProvider>
  );
}

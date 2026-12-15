import "../location"; // defines the background GPS task before anything else runs
import { QueryClientProvider } from "@tanstack/react-query";
import * as Notifications from "expo-notifications";
import { router, Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import { useEffect } from "react";
import { SafeAreaProvider } from "react-native-safe-area-context";
import { saveSession, setUnauthorizedHandler } from "../api";
import { disconnectLive, queryClient } from "../live";
import { stopTracking } from "../location";

Notifications.setNotificationHandler({
  handleNotification: async () => ({ shouldPlaySound: true, shouldSetBadge: false, shouldShowBanner: true, shouldShowList: true }),
});

export default function Layout() {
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

  return (
    <SafeAreaProvider>
      <QueryClientProvider client={queryClient}>
        <StatusBar style="dark" />
        <Stack screenOptions={{ headerShown: false, animation: "fade" }} />
      </QueryClientProvider>
    </SafeAreaProvider>
  );
}

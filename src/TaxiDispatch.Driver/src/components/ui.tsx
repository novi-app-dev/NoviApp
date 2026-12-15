import { useRef, useState, type ReactNode } from "react";
import { ActivityIndicator, Animated, PanResponder, Pressable, StyleSheet, Text, View, type ViewStyle } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";

// Shared look: dark header bar, white bottom sheet, big buttons (gloves, a moving car), swipe buttons for the ride
// steps so a pocket touch never marks a passenger as picked up.

export const colours = {
  dark: "#111827", text: "#111827", muted: "#6b7280", line: "#e5e7eb", bg: "#f3f4f6",
  primary: "#2563eb", green: "#16a34a", red: "#dc2626", amber: "#d97706", white: "#fff",
};

export function Button({ title, onPress, colour = colours.primary, outline, disabled, busy, style, big }: {
  title: string; onPress: () => void; colour?: string; outline?: boolean; disabled?: boolean; busy?: boolean; style?: ViewStyle; big?: boolean;
}) {
  return (
    <Pressable
      onPress={onPress}
      disabled={disabled || busy}
      style={({ pressed }) => [
        styles.button, big && styles.big,
        outline ? { borderColor: colour, borderWidth: 2, backgroundColor: colours.white } : { backgroundColor: colour },
        (disabled || busy) && { opacity: 0.5 }, pressed && { opacity: 0.8 }, style,
      ]}>
      {busy ? <ActivityIndicator color={outline ? colour : colours.white} />
        : <Text style={[styles.buttonText, big && { fontSize: 20 }, outline && { color: colour }]}>{title}</Text>}
    </Pressable>
  );
}

/** Slide the knob to the end to confirm (Uber / Bolt style). */
export function SwipeButton({ title, onSwiped, colour = colours.green, busy }: {
  title: string; onSwiped: () => void; colour?: string; busy?: boolean;
}) {
  const [width, setWidth] = useState(0);
  const x = useRef(new Animated.Value(0)).current;
  const knob = 56;
  const max = Math.max(0, width - knob - 8);
  const pan = useRef(PanResponder.create({
    onStartShouldSetPanResponder: () => true,
    onMoveShouldSetPanResponder: () => true,
    onPanResponderMove: (_, g) => x.setValue(Math.min(Math.max(0, g.dx), maxRef.current)),
    onPanResponderRelease: (_, g) => {
      if (g.dx >= maxRef.current * 0.85 && maxRef.current > 0) {
        Animated.timing(x, { toValue: maxRef.current, duration: 80, useNativeDriver: false }).start(() => {
          swiped.current();
          Animated.timing(x, { toValue: 0, duration: 250, delay: 300, useNativeDriver: false }).start();
        });
      } else Animated.spring(x, { toValue: 0, useNativeDriver: false }).start();
    },
  })).current;
  const maxRef = useRef(max);
  maxRef.current = max;
  const swiped = useRef(onSwiped);
  swiped.current = onSwiped;

  return (
    <View style={[styles.swipe, { backgroundColor: colour }]} onLayout={e => setWidth(e.nativeEvent.layout.width)}>
      <Text style={styles.swipeText}>{title}</Text>
      {busy ? <ActivityIndicator color={colours.white} style={styles.swipeBusy} /> : (
        <Animated.View {...pan.panHandlers} style={[styles.knob, { transform: [{ translateX: x }] }]}>
          <Text style={[styles.knobArrow, { color: colour }]}>»</Text>
        </Animated.View>
      )}
    </View>
  );
}

export function Sheet({ children, style }: { children: ReactNode; style?: ViewStyle }) {
  // Android 15 draws apps edge to edge: keep the buttons above the system navigation bar
  const insets = useSafeAreaInsets();
  return <View style={[styles.sheet, { paddingBottom: 16 + insets.bottom }, style]}>{children}</View>;
}

export function Row({ label, value, strong }: { label: string; value: ReactNode; strong?: boolean }) {
  return (
    <View style={styles.row}>
      <Text style={styles.rowLabel}>{label}</Text>
      <Text style={[styles.rowValue, strong && { fontWeight: "700", fontSize: 17 }]}>{value}</Text>
    </View>
  );
}

export const styles = StyleSheet.create({
  button: { minHeight: 52, borderRadius: 12, paddingHorizontal: 18, alignItems: "center", justifyContent: "center" },
  big: { minHeight: 64, borderRadius: 16 },
  buttonText: { color: colours.white, fontSize: 17, fontWeight: "700" },
  swipe: { height: 64, borderRadius: 32, justifyContent: "center", overflow: "hidden" },
  swipeText: { color: colours.white, fontSize: 18, fontWeight: "700", textAlign: "center", paddingLeft: 40 },
  swipeBusy: { position: "absolute", left: 22 },
  knob: { position: "absolute", left: 4, width: 56, height: 56, borderRadius: 28, backgroundColor: colours.white,
    alignItems: "center", justifyContent: "center" },
  knobArrow: { fontSize: 30, fontWeight: "800", marginTop: -4 },
  sheet: { backgroundColor: colours.white, borderTopLeftRadius: 20,
    borderTopRightRadius: 20, padding: 16, gap: 12, elevation: 12, shadowColor: "#000", shadowOpacity: 0.2,
    shadowRadius: 10 },
  row: { flexDirection: "row", justifyContent: "space-between", paddingVertical: 6, gap: 12 },
  rowLabel: { color: colours.muted, fontSize: 15 },
  rowValue: { color: colours.text, fontSize: 15, flexShrink: 1, textAlign: "right" },
  input: { borderWidth: 1, borderColor: "#d1d5db", borderRadius: 10, paddingHorizontal: 14, paddingVertical: 12, fontSize: 17,
    backgroundColor: colours.white, color: colours.text },
  h1: { fontSize: 24, fontWeight: "800", color: colours.text },
  muted: { color: colours.muted, fontSize: 14 },
  error: { color: colours.red, fontSize: 15 },
});

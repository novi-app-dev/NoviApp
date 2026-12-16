import { useRef, useState, type ReactNode } from "react";
import { ActivityIndicator, Animated, PanResponder, Pressable, StyleSheet, Text as RNText, View, type TextProps, type ViewStyle } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";

// Shared look: dark header bar, white bottom sheet, big buttons (gloves, a moving car), swipe buttons for the ride
// steps so a pocket touch never marks a passenger as picked up.

export type ThemeName = "light" | "dark" | "taxi" | "contrast";
type Palette = {
  dark: string; text: string; muted: string; line: string; bg: string; surface: string; input: string;
  primary: string; onPrimary: string; green: string; red: string; amber: string; white: string;
};

/** Colour themes (user's choices; same names as the dispatcher screens). "dark" = the header bar colour. */
export const PALETTES: Record<ThemeName, Palette> = {
  light: { dark: "#111827", text: "#111827", muted: "#6b7280", line: "#e5e7eb", bg: "#f3f4f6", surface: "#ffffff", input: "#d1d5db",
    primary: "#2563eb", onPrimary: "#ffffff", green: "#16a34a", red: "#dc2626", amber: "#d97706", white: "#ffffff" },
  dark: { dark: "#0b0f17", text: "#e6e9ef", muted: "#9aa4b2", line: "#2e3a4c", bg: "#0f1520", surface: "#1a2230", input: "#45536a",
    primary: "#4f8cff", onPrimary: "#ffffff", green: "#22c55e", red: "#f87171", amber: "#f59e0b", white: "#ffffff" },
  taxi: { dark: "#17181c", text: "#17181c", muted: "#5f6168", line: "#ddd6c4", bg: "#f4f1e8", surface: "#ffffff", input: "#c7bb98",
    primary: "#ffc72c", onPrimary: "#17181c", green: "#16a34a", red: "#dc2626", amber: "#d97706", white: "#ffffff" },
  contrast: { dark: "#000000", text: "#000000", muted: "#222222", line: "#000000", bg: "#ffffff", surface: "#ffffff", input: "#000000",
    primary: "#0033cc", onPrimary: "#ffffff", green: "#006b2e", red: "#b00000", amber: "#7a3d00", white: "#ffffff" },
};

/** The current theme's colours (changed in place by setPalette; screens read them while rendering). */
export const colours: Palette = { ...PALETTES.light };

/** Text colour on a button / pill of this background (black on taxi yellow, else white). */
export const textOn = (background: string) => background === colours.primary ? colours.onPrimary : colours.white;

export function setPalette(name: ThemeName) {
  Object.assign(colours, PALETTES[name]);
  styles = makeStyles();
}

/** Text in the theme's text colour (React Native's default is black, unreadable on the dark theme); own colours win. */
export function Text(props: TextProps) {
  return <RNText {...props} style={[{ color: colours.text }, props.style]} />;
}

export function Button({ title, onPress, colour = colours.primary, outline, disabled, busy, style, big }: {
  title: string; onPress: () => void; colour?: string; outline?: boolean; disabled?: boolean; busy?: boolean; style?: ViewStyle; big?: boolean;
}) {
  return (
    <Pressable
      onPress={onPress}
      disabled={disabled || busy}
      style={({ pressed }) => [
        styles.button, big && styles.big,
        outline ? { borderColor: colour, borderWidth: 2, backgroundColor: colours.surface } : { backgroundColor: colour },
        (disabled || busy) && { opacity: 0.5 }, pressed && { opacity: 0.8 }, style,
      ]}>
      {busy ? <ActivityIndicator color={outline ? colour : textOn(colour)} />
        : <Text style={[styles.buttonText, { color: outline ? colour : textOn(colour) }, big && { fontSize: 20 }]}>{title}</Text>}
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

/** Shared styles, rebuilt when the theme changes (live binding: importers always see the current ones). */
export let styles = makeStyles();

function makeStyles() { return StyleSheet.create({
  button: { minHeight: 52, borderRadius: 12, paddingHorizontal: 18, alignItems: "center", justifyContent: "center" },
  big: { minHeight: 64, borderRadius: 16 },
  buttonText: { color: colours.white, fontSize: 17, fontWeight: "700" },
  swipe: { height: 64, borderRadius: 32, justifyContent: "center", overflow: "hidden" },
  swipeText: { color: colours.white, fontSize: 18, fontWeight: "700", textAlign: "center", paddingLeft: 40 },
  swipeBusy: { position: "absolute", left: 22 },
  knob: { position: "absolute", left: 4, width: 56, height: 56, borderRadius: 28, backgroundColor: colours.white,
    alignItems: "center", justifyContent: "center" },
  knobArrow: { fontSize: 30, fontWeight: "800", marginTop: -4 },
  sheet: { backgroundColor: colours.surface, borderTopLeftRadius: 20,
    borderTopRightRadius: 20, padding: 16, gap: 12, elevation: 12, shadowColor: "#000", shadowOpacity: 0.2,
    shadowRadius: 10 },
  row: { flexDirection: "row", justifyContent: "space-between", paddingVertical: 6, gap: 12 },
  rowLabel: { color: colours.muted, fontSize: 15 },
  rowValue: { color: colours.text, fontSize: 15, flexShrink: 1, textAlign: "right" },
  input: { borderWidth: 1, borderColor: colours.input, borderRadius: 10, paddingHorizontal: 14, paddingVertical: 12, fontSize: 17,
    backgroundColor: colours.surface, color: colours.text },
  h1: { fontSize: 24, fontWeight: "800", color: colours.text },
  muted: { color: colours.muted, fontSize: 14 },
  error: { color: colours.red, fontSize: 15 },
}); }

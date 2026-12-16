import { useEffect, useState } from "react";
import { ActivityIndicator, FlatList, KeyboardAvoidingView, Modal, Platform, Pressable, TextInput, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { api, type Place } from "../api";
import { shortPlace } from "../format";
import { t } from "../i18n";
import { Button, colours, styles, Text } from "./ui";

// The passenger says where to go: type → places (★ = saved place) and map addresses → tap one.
export default function DestinationPicker({ onPick, onClose, busy, error }: {
  onPick: (p: { address: string; lat: number; lng: number }) => void; onClose: () => void; busy: boolean; error: string | null;
}) {
  const insets = useSafeAreaInsets();
  const [text, setText] = useState("");
  const [places, setPlaces] = useState<Place[]>([]);
  const [searching, setSearching] = useState(false);
  const [failed, setFailed] = useState<string | null>(null);

  useEffect(() => {
    const q = text.trim();
    if (q.length < 2) { setPlaces([]); return; }
    let stale = false;
    const timer = setTimeout(() => {
      setSearching(true);
      api<Place[]>(`/api/driver/places?q=${encodeURIComponent(q)}`)
        .then(list => { if (!stale) { setPlaces(list); setFailed(null); } })
        .catch(e => { if (!stale) setFailed((e as Error).message); })
        .finally(() => { if (!stale) setSearching(false); });
    }, 400);
    return () => { stale = true; clearTimeout(timer); };
  }, [text]);

  return (
    <Modal visible transparent animationType="slide" onRequestClose={onClose}>
      <KeyboardAvoidingView behavior={Platform.OS === "ios" ? "padding" : "height"} style={{ flex: 1, justifyContent: "flex-end", backgroundColor: "rgba(0,0,0,.35)" }}>
        <View style={{ backgroundColor: colours.surface, borderTopLeftRadius: 20, borderTopRightRadius: 20, padding: 20,
          paddingBottom: 20 + insets.bottom, gap: 12, maxHeight: "85%" }}>
          <Text style={styles.h1}>{t("Destination")}</Text>
          <View style={{ flexDirection: "row", alignItems: "center", gap: 8 }}>
            <TextInput style={[styles.input, { flex: 1 }]} value={text} onChangeText={setText} autoFocus
              placeholder={t("Street, place or town…")} placeholderTextColor={colours.muted} autoCorrect={false} />
            {searching && <ActivityIndicator color={colours.primary} />}
          </View>
          {failed && <Text style={styles.error}>{failed}</Text>}
          {error && <Text style={styles.error}>{error}</Text>}
          <FlatList
            data={places}
            keyExtractor={(p, i) => `${p.lat},${p.lng},${i}`}
            keyboardShouldPersistTaps="handled"
            style={{ flexGrow: 0 }}
            ListEmptyComponent={text.trim().length >= 2 && !searching && !failed
              ? <Text style={styles.muted}>{t("Nothing found")}</Text> : undefined}
            renderItem={({ item: p }) => {
              const label = shortPlace(p.displayName, p.category === "poi");
              return (
                <Pressable disabled={busy} onPress={() => onPick({ address: label, lat: p.lat, lng: p.lng })}
                  style={({ pressed }) => ({ paddingVertical: 12, borderTopWidth: 1, borderTopColor: colours.line, opacity: pressed ? 0.6 : 1 })}>
                  <Text style={{ fontSize: 17, fontWeight: "600" }}>{p.category === "poi" ? "★ " : "🅱 "}{label}</Text>
                  {label !== p.displayName && <Text style={styles.muted} numberOfLines={1}>{p.displayName}</Text>}
                </Pressable>
              );
            }}
          />
          <Button title={t("Back")} onPress={onClose} outline colour={colours.muted} disabled={busy} />
        </View>
      </KeyboardAvoidingView>
    </Modal>
  );
}

import { useQuery, useQueryClient } from "@tanstack/react-query";
import { router, useLocalSearchParams } from "expo-router";
import { useEffect, useRef, useState } from "react";
import { FlatList, KeyboardAvoidingView, Platform, Pressable, ScrollView, TextInput, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { api, post, type Message } from "../api";
import { dateTime, t } from "../i18n";
import { Button, colours, styles, Text } from "../components/ui";

// Chat with dispatch: the thread, predefined replies (admin "Predefined messages – driver") and a text box.
export default function Messages() {
  const qc = useQueryClient();
  const { rideId } = useLocalSearchParams<{ rideId?: string }>();
  const [text, setText] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const list = useRef<FlatList<Message>>(null);

  const messages = useQuery({ queryKey: ["messages"], queryFn: () => api<Message[]>("/api/driver/messages?limit=100"), refetchInterval: 15000 });
  const canned = useQuery({ queryKey: ["canned"], queryFn: () => api<{ id: number; text: string }[]>("/api/driver/canned"), staleTime: 300000 });

  // opening the thread marks dispatch's messages as read
  const lastId = messages.data?.[messages.data.length - 1]?.id;
  const unread = messages.data?.some(m => m.direction === "ToDriver" && !m.readAt);
  useEffect(() => {
    if (lastId && unread) post("/api/driver/messages/read", { upToId: lastId }).then(() => qc.invalidateQueries({ queryKey: ["messages"] })).catch(() => {});
  }, [lastId, unread, qc]);

  async function send(body: string) {
    if (!body.trim()) return;
    setBusy(true);
    setError(null);
    try {
      await post("/api/driver/messages", { text: body.trim(), rideId: rideId ? Number(rideId) : null });
      setText("");
      await qc.invalidateQueries({ queryKey: ["messages"] });
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: colours.bg }}>
      <KeyboardAvoidingView behavior={Platform.OS === "ios" ? "padding" : "height"} style={{ flex: 1 }}>
        <View style={{ flexDirection: "row", alignItems: "center", gap: 12, padding: 12, backgroundColor: colours.surface }}>
          <Pressable onPress={() => router.back()} hitSlop={12}><Text style={{ fontSize: 26 }}>‹</Text></Pressable>
          <Text style={[styles.h1, { fontSize: 20 }]}>{t("Messages")}</Text>
        </View>
        <FlatList
          ref={list}
          data={messages.data ?? []}
          keyExtractor={m => String(m.id)}
          contentContainerStyle={{ padding: 12, gap: 8 }}
          onContentSizeChange={() => list.current?.scrollToEnd({ animated: false })}
          ListEmptyComponent={<Text style={[styles.muted, { textAlign: "center", marginTop: 40 }]}>{t("No messages yet")}</Text>}
          renderItem={({ item: m }) => {
            const mine = m.direction === "FromDriver";
            return (
              <View style={{ alignSelf: mine ? "flex-end" : "flex-start", maxWidth: "85%", backgroundColor: mine ? colours.primary : colours.surface,
                borderRadius: 14, padding: 10, gap: 2 }}>
                {!mine && <Text style={{ fontSize: 12, fontWeight: "700", color: colours.muted }}>{m.broadcastId ? `📢 ${t("To all drivers")}` : (m.sentBy ?? t("Dispatch"))}</Text>}
                <Text style={{ fontSize: 16, color: mine ? colours.onPrimary : colours.text }}>{m.text}</Text>
                <Text style={{ fontSize: 11, color: mine ? "#dbeafe" : colours.muted, textAlign: "right" }}>
                  {dateTime(m.sentAt)}{m.rideId ? ` · #${m.rideId}` : ""}
                </Text>
              </View>
            );
          }}
        />
        {!!canned.data?.length && (
          <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={{ gap: 8, paddingHorizontal: 12, paddingVertical: 6 }}
            style={{ flexGrow: 0 }} keyboardShouldPersistTaps="handled">
            {canned.data.map(c => (
              <Pressable key={c.id} onPress={() => send(c.text)} disabled={busy}
                style={{ borderWidth: 1, borderColor: colours.primary, borderRadius: 18, paddingHorizontal: 14, paddingVertical: 8, backgroundColor: colours.surface }}>
                <Text style={{ color: colours.primary, fontWeight: "600" }}>{c.text}</Text>
              </Pressable>
            ))}
          </ScrollView>
        )}
        {error && <Text style={[styles.error, { paddingHorizontal: 12 }]}>{error}</Text>}
        <View style={{ flexDirection: "row", gap: 8, padding: 12, backgroundColor: colours.surface }}>
          <TextInput style={[styles.input, { flex: 1 }]} value={text} onChangeText={setText} placeholder={t("Write a message…")}
            placeholderTextColor={colours.muted} maxLength={500} multiline />
          <Button title={t("Send")} onPress={() => send(text)} busy={busy} disabled={!text.trim()} />
        </View>
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}

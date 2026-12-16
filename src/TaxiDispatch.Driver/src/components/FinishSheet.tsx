import { useQuery } from "@tanstack/react-query";
import { useEffect, useState } from "react";
import { Keyboard, KeyboardAvoidingView, Modal, Platform, Pressable, TextInput, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { api, session, type PaymentType, type Ride } from "../api";
import { parsePrice, priceRange } from "../format";
import { t } from "../i18n";
import { Button, colours, styles, Text } from "./ui";

// End ride: the driver types the taximeter amount (user's choice; the info price is the hint) and confirms how the
// passenger paid (preselected from the order; company rides paid later by invoice stay locked).

/** Known codes in the driver's language, other types by their name. */
const paymentLabel = (p: { code: string; name: string }) =>
  ({ CASH: t("Cash"), CARD: t("Card"), INV: t("Invoice") } as Record<string, string>)[p.code] ?? p.name;

export default function FinishSheet({ ride, onFinish, onClose, busy, error }: {
  ride: Ride; onFinish: (price: number, paymentTypeId: number | null) => void; onClose: () => void; busy: boolean; error: string | null;
}) {
  const insets = useSafeAreaInsets();
  const keyboard = useKeyboardHeight();
  const [text, setText] = useState("");
  const types = useQuery({ queryKey: ["paymentTypes"], queryFn: () => api<PaymentType[]>("/api/driver/payment-types"), staleTime: 3600000 });
  const [payment, setPayment] = useState<number | null>(null);
  const ordered = types.data?.find(p => p.code === ride.paymentCode)?.id ?? null;
  useEffect(() => { setPayment(ordered); }, [ordered]);
  const locked = ride.companyInvoice;
  // a ride ordered without a payment type: the driver must say how it was paid
  const mustChoose = !locked && !ride.paymentCode && !!types.data?.length;
  const price = parsePrice(text);
  const hint = priceRange(ride.estimatedPriceMin, ride.estimatedPriceMax, session.lang);

  return (
    <Modal visible transparent animationType="slide" onRequestClose={onClose}>
      <KeyboardAvoidingView behavior={Platform.OS === "ios" ? "padding" : undefined} style={{ flex: 1, justifyContent: "flex-end", backgroundColor: "rgba(0,0,0,.35)", paddingBottom: keyboard }}>
        <View style={{ backgroundColor: colours.surface, borderTopLeftRadius: 20, borderTopRightRadius: 20, padding: 20, paddingBottom: 20 + (keyboard ? 0 : insets.bottom), gap: 14 }}>
          <Text style={styles.h1}>{t("End ride")}</Text>
          <Text style={styles.muted}>{t("Taximeter amount")}</Text>
          <View style={{ flexDirection: "row", alignItems: "center", gap: 10 }}>
            <TextInput
              value={text}
              onChangeText={setText}
              keyboardType="decimal-pad"
              autoFocus
              placeholder={hint ?? "0,00"}
              style={[styles.input, { flex: 1, fontSize: 32, fontWeight: "800", textAlign: "right" }]}
            />
            <Text style={{ fontSize: 28, fontWeight: "700" }}>€</Text>
          </View>
          {hint && <Text style={styles.muted}>{t("Info price {price}", { price: hint })}</Text>}
          {locked ? (
            ride.paymentType && <Text style={{ fontSize: 16 }}>{t("Payment: {type}", { type: ride.paymentType })}</Text>
          ) : !!types.data?.length && (
            <View style={{ gap: 6 }}>
              <Text style={styles.muted}>{t("Paid with")}</Text>
              <View style={{ flexDirection: "row", gap: 8 }}>
                {types.data.map(p => {
                  const on = payment === p.id;
                  return (
                    <Pressable key={p.id} onPress={() => setPayment(p.id)} disabled={busy}
                      style={{ flex: 1, minHeight: 52, borderRadius: 12, borderWidth: 2, alignItems: "center", justifyContent: "center",
                        borderColor: on ? colours.primary : colours.line, backgroundColor: on ? "#dbeafe" : colours.surface }}>
                      <Text style={{ fontSize: 17, fontWeight: on ? "800" : "600", color: on ? colours.primary : colours.text }}>
                        {p.code === "CASH" ? "💶 " : p.code === "CARD" ? "💳 " : ""}{paymentLabel(p)}
                      </Text>
                    </Pressable>
                  );
                })}
              </View>
              {ride.paymentType && !types.data.some(p => p.code === ride.paymentCode) && (
                <Text style={styles.muted}>{t("Payment: {type}", { type: ride.paymentType })}</Text>
              )}
            </View>
          )}
          {ride.companyInvoice && ride.company && (
            <Text style={{ fontSize: 16, color: colours.amber, fontWeight: "700" }}>{t("Invoice to {company}: the passenger doesn't pay", { company: ride.company })}</Text>
          )}
          {error && <Text style={styles.error}>{error}</Text>}
          <View style={{ flexDirection: "row", gap: 12 }}>
            <Button title={t("Back")} onPress={onClose} outline colour={colours.muted} style={{ flex: 1 }} disabled={busy} />
            <Button title={t("Finish")} onPress={() => price != null && onFinish(price, locked || payment === ordered ? null : payment)}
              colour={colours.green} style={{ flex: 2 }} disabled={price == null || (mustChoose && payment == null)} busy={busy} big />
          </View>
        </View>
      </KeyboardAvoidingView>
    </Modal>
  );
}

/** Android (edge-to-edge, inside a Modal) does not resize for the keyboard: lift the sheet above it ourselves. */
function useKeyboardHeight() {
  const [height, setHeight] = useState(0);
  useEffect(() => {
    if (Platform.OS !== "android") return;
    const show = Keyboard.addListener("keyboardDidShow", e => setHeight(e.endCoordinates.height));
    const hide = Keyboard.addListener("keyboardDidHide", () => setHeight(0));
    return () => { show.remove(); hide.remove(); };
  }, []);
  return height;
}

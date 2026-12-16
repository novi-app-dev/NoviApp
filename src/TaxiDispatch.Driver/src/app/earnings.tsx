import { useQuery } from "@tanstack/react-query";
import { router } from "expo-router";
import { useState } from "react";
import { Pressable, ScrollView, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { api, session, type Earnings as EarningsDto, type Rating, type RideLine } from "../api";
import { money, periodRange, type Period } from "../format";
import { dateTime, t } from "../i18n";
import { Row, colours, styles, Text } from "../components/ui";

const PERIODS: [Period, string][] = [["today", "Today"], ["week", "This week"], ["month", "This month"]];

// Earnings: Today / This week / This month totals, a bar per day, the ride list and the rating.
export default function Earnings() {
  const [period, setPeriod] = useState<Period>("today");
  const { from, to } = periodRange(period, new Date());
  const lang = session.lang;

  const totals = useQuery({ queryKey: ["rides", "earnings", from, to], queryFn: () => api<EarningsDto>(`/api/driver/earnings?from=${from}&to=${to}`) });
  const rides = useQuery({ queryKey: ["rides", "list", from, to], queryFn: () => api<RideLine[]>(`/api/driver/rides?from=${from}&to=${to}`) });
  const rating = useQuery({ queryKey: ["rating"], queryFn: () => api<Rating>("/api/driver/rating"), staleTime: 300000 });
  const e = totals.data;
  const maxDay = Math.max(1, ...(e?.days ?? []).map(d => d.earned));

  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: colours.bg }}>
      <View style={{ flexDirection: "row", alignItems: "center", gap: 12, padding: 12, backgroundColor: colours.surface }}>
        <Pressable onPress={() => router.back()} hitSlop={12}><Text style={{ fontSize: 26 }}>‹</Text></Pressable>
        <Text style={[styles.h1, { fontSize: 20 }]}>{t("Earnings")}</Text>
      </View>
      <ScrollView contentContainerStyle={{ padding: 12, gap: 12 }}>
        <View style={{ flexDirection: "row", backgroundColor: colours.line, borderRadius: 12, padding: 4 }}>
          {PERIODS.map(([p, label]) => (
            <Pressable key={p} onPress={() => setPeriod(p)}
              style={{ flex: 1, paddingVertical: 10, borderRadius: 9, backgroundColor: period === p ? colours.surface : "transparent" }}>
              <Text style={{ textAlign: "center", fontWeight: period === p ? "800" : "500" }}>{t(label)}</Text>
            </Pressable>
          ))}
        </View>

        <View style={card}>
          <Text style={styles.muted}>{t("Earned")}</Text>
          <Text style={{ fontSize: 36, fontWeight: "900" }}>{money(e?.earned ?? 0, lang)}</Text>
          <Text style={styles.muted}>{t("{rides} rides · {amount}", { rides: e?.rides ?? 0, amount: money(e?.earned ?? 0, lang) })}</Text>
          {(e?.days.length ?? 0) > 1 && (
            <View style={{ flexDirection: "row", alignItems: "flex-end", gap: 4, height: 80, marginTop: 10 }}>
              {e!.days.map(d => (
                <View key={d.day} style={{ flex: 1, alignItems: "center", gap: 2 }}>
                  <View style={{ width: "80%", height: Math.max(2, (d.earned / maxDay) * 64), backgroundColor: colours.primary, borderRadius: 3 }} />
                  <Text style={{ fontSize: 9, color: colours.muted }}>{Number(d.day.slice(8))}</Text>
                </View>
              ))}
            </View>
          )}
        </View>

        <View style={card}>
          <Row label={t("Cash")} value={money(e?.cash ?? 0, lang)} />
          <Row label={t("Card")} value={money(e?.card ?? 0, lang)} />
          <Row label={t("Invoice")} value={money(e?.invoice ?? 0, lang)} />
          {e?.monthlyPayment ? <Row label={t("Commission")} value={t("Monthly fee instead of commission")} />
            : <Row label={t("Commission")} value={money(e?.commission ?? 0, lang)} />}
          {!!e?.noShows && <Row label={t("No-shows")} value={String(e.noShows)} />}
        </View>

        {rating.data && rating.data.count > 0 && (
          <View style={card}>
            <Text style={{ fontWeight: "800", fontSize: 16 }}>{t("Your rating")}</Text>
            <Text style={{ fontSize: 28, fontWeight: "900", color: colours.amber }}>
              ★ {rating.data.average?.toFixed(2)} <Text style={styles.muted}>{t("{n} ratings", { n: rating.data.count })}</Text>
            </Text>
            {rating.data.recent.filter(r => r.comment).slice(0, 5).map((r, i) => (
              <Text key={i} style={{ fontSize: 14 }}>{"★".repeat(r.stars)} „{r.comment}“</Text>
            ))}
          </View>
        )}

        <View style={card}>
          <Text style={{ fontWeight: "800", fontSize: 16 }}>{t("Rides")}</Text>
          {rides.data?.length === 0 && <Text style={styles.muted}>{t("No rides in this period")}</Text>}
          {rides.data?.map(r => (
            <View key={r.id} style={{ borderTopWidth: 1, borderTopColor: colours.line, paddingVertical: 8, gap: 2 }}>
              <View style={{ flexDirection: "row", justifyContent: "space-between" }}>
                <Text style={styles.muted}>{dateTime(r.at)} · #{r.id}</Text>
                <Text style={{ fontWeight: "800", color: r.status === "Completed" ? colours.text : colours.red }}>
                  {r.status === "Completed" ? money(r.price, lang) : t(r.status)}
                </Text>
              </View>
              <Text numberOfLines={1}>🅰 {r.pickup ?? "–"}</Text>
              {r.destination && <Text numberOfLines={1} style={styles.muted}>🅱 {r.destination}</Text>}
              {r.paymentType && r.status === "Completed" && <Text style={styles.muted}>{r.paymentType}</Text>}
            </View>
          ))}
        </View>
      </ScrollView>
    </SafeAreaView>
  );
}

const card = { backgroundColor: colours.surface, borderRadius: 14, padding: 16, gap: 4 } as const;

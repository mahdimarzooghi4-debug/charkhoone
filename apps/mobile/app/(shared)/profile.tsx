import { useEffect, useState } from "react";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { getPhoneNationalIdentityStatus, type PhoneNationalIdentityStatus } from "@/api/mobileApi";
import { Pressable, ScrollView, StyleSheet, Text, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { useRouter } from "expo-router";
import { useMobileBootstrap } from "@/api/useMobileBootstrap";
import { PrimaryNavigation } from "@/components/PrimaryNavigation";
import { applicationStatusLabel } from "@/api/contractRegistrationData";
import { EditableMobileAccount } from "@/components/EditableMobileAccount";
import { MobileNotifications } from "@/components/MobileNotifications";
import { colors, fonts, radii } from "@/theme";

export default function ProfileScreen() {
  const router = useRouter();
  const { status, data, error, loading } = useMobileBootstrap();
  const { apiRequest } = useMobileAuth();
  const [identity, setIdentity] = useState<PhoneNationalIdentityStatus | null>(null);
  const [identityUnavailable, setIdentityUnavailable] = useState(false);

  useEffect(() => {
    if (status === "unauthenticated" || status === "config-error") {
      router.replace("/(auth)/login");
    }
  }, [router, status]);

  useEffect(() => {
    if (status !== "authenticated") return;
    let active = true;
    getPhoneNationalIdentityStatus(apiRequest)
      .then(result => { if (active) { setIdentity(result); setIdentityUnavailable(false); } })
      .catch(() => { if (active) { setIdentity(null); setIdentityUnavailable(true); } });
    return () => { active = false; };
  }, [status, apiRequest]);

  return (
    <SafeAreaView style={styles.safe}>
      <ScrollView contentContainerStyle={styles.scroll} showsVerticalScrollIndicator={false}>
        <Text style={styles.screenTitle}>حساب من</Text>
        <EditableMobileAccount />

        <View style={styles.card}>
          <Text style={styles.cardTitle}>خلاصه حساب</Text>
          {loading ? <Text style={styles.value}>در حال دریافت...</Text> : null}
          {error ? <Text style={styles.error}>دریافت اطلاعات حساب ناموفق بود. دوباره تلاش کنید.</Text> : null}
          {data ? (
            <>
              <View style={styles.row}>
                <Text style={styles.value}>{data.latestCreditApplication ? applicationStatusLabel(data.latestCreditApplication.status) : "ثبت نشده"}</Text>
                <Text style={styles.label}>آخرین درخواست</Text>
              </View>
              <View style={styles.row}>
                <Text style={styles.value}>{data.contracts.length.toLocaleString("fa-IR")}</Text>
                <Text style={styles.label}>قراردادهای من</Text>
              </View>
              <View style={styles.row}>
                <Text style={styles.value}>{data.payments.length.toLocaleString("fa-IR")}</Text>
                <Text style={styles.label}>سوابق مالی قابل مشاهده</Text>
              </View>
            </>
          ) : null}
        </View>

        <View style={styles.card}>
          <Text style={styles.cardTitle}>تطبیق مالکیت موبایل و کد ملی</Text>
          <Text style={styles.value}>
            {identityUnavailable ? "وضعیت در دسترس نیست" : identity?.verified
              ? "تأیید شده"
              : identity ? "هنوز تأیید نشده" : "در حال بررسی وضعیت..."}
          </Text>
          {identity?.requiresVerifiedPhone ? (
            <Text style={styles.note}>برای بررسی مالکیت، ابتدا شماره موبایل خود را تأیید کنید.</Text>
          ) : null}
          <Text style={styles.note}>برای استفاده از خدمات مالی و قراردادی، تطبیق شماره موبایل و کد ملی لازم است.</Text>
        </View>

        <View style={styles.card}>
          <Text style={styles.cardTitle}>اعلان‌های حساب</Text>
          <MobileNotifications data={data} />
          <Text style={styles.note}>برای مشاهده وضعیت درخواست، قرارداد و پرداخت، زنگوله را لمس کنید.</Text>
        </View>

        <View style={styles.card}>
          <Pressable accessibilityRole="button" onPress={() => router.push("/legal/terms")} style={styles.legalRow}><Text style={styles.legalLabel}>قوانین استفاده</Text></Pressable>
          <Pressable accessibilityRole="button" onPress={() => router.push("/legal/privacy")} style={styles.legalRow}><Text style={styles.legalLabel}>حریم خصوصی</Text></Pressable>
        </View>
        <Pressable style={styles.signOut} onPress={() => router.push("/(shared)/sign-out")}>
          <Text style={styles.signOutText}>خروج از حساب</Text>
        </Pressable>
      </ScrollView>

      <PrimaryNavigation active="profile" />
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  scroll: { paddingHorizontal: 16, paddingTop: 18, paddingBottom: 32, gap: 24 },
  screenTitle: { color: colors.page, fontFamily: fonts.bold, fontSize: 22, textAlign: "right", writingDirection: "rtl" },
  card: { backgroundColor: colors.surface, borderWidth: 1, borderColor: colors.border, borderRadius: radii.lg, padding: 16, gap: 12 },
  cardTitle: { color: colors.text, fontFamily: fonts.semibold, fontSize: 15, textAlign: "right", writingDirection: "rtl" },
  row: { minHeight: 30, flexDirection: "row", alignItems: "center", justifyContent: "space-between", gap: 12 },
  label: { color: "#58645F", fontFamily: fonts.regular, fontSize: 12, textAlign: "right", writingDirection: "rtl" },
  value: { color: colors.text, fontFamily: fonts.medium, fontSize: 12 },
  note: { color: "#58645F", fontFamily: fonts.regular, fontSize: 10, lineHeight: 17, textAlign: "right", writingDirection: "rtl" },
  error: { color: "#B91C1C", fontFamily: fonts.medium, fontSize: 11, lineHeight: 18, textAlign: "right", writingDirection: "rtl" },
  signOut: { alignItems: "center", paddingVertical: 14 },
  signOutText: { color: "#FF383C", fontFamily: fonts.semibold, fontSize: 14, writingDirection: "rtl" },
  legalRow: { minHeight: 44, justifyContent: "center" },
  legalLabel: { color: colors.primary, fontFamily: fonts.semibold, textAlign: "right", writingDirection: "rtl", fontSize: 14 },
});

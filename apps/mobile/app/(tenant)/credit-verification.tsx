import { useEffect, useState } from "react";
import { ScrollView, StyleSheet, Text, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { useRouter } from "expo-router";
import { AppButton } from "@/components/AppButton";
import { AppHeader } from "@/components/AppHeader";
import { AppTextField } from "@/components/AppTextField";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { useMobileBootstrap } from "@/api/useMobileBootstrap";
import { getCreditVerificationStatus } from "@/api/mobileApi";
import { colors, fonts, radii } from "@/theme";

export default function CreditVerificationScreen() {
  const router = useRouter();
  const { status, apiRequest } = useMobileAuth();
  const { data, error, loading } = useMobileBootstrap();
  const applicationId = data?.latestCreditApplication?.creditApplicationId;
  const [unavailable, setUnavailable] = useState(false);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    if (status === "unauthenticated" || status === "config-error") router.replace("/(auth)/login");
    setUnavailable(false); setFailed(false);
    if (status !== "authenticated" || !applicationId) return;
    const controller = new AbortController();
    getCreditVerificationStatus(apiRequest, applicationId, controller.signal)
      .then(() => { if (!controller.signal.aborted) setUnavailable(true); })
      .catch(() => { if (!controller.signal.aborted) setFailed(true); });
    return () => controller.abort();
  }, [status, applicationId, apiRequest, router]);

  if (status !== "authenticated") return null;
  return <SafeAreaView style={styles.safe}>
    <AppHeader title="اعتبارسنجی" />
    <ScrollView contentContainerStyle={styles.content}>
      <View style={styles.card}>
        <Text style={styles.title}>تأیید کد شرکت اعتبارسنجی</Text>
        <Text style={styles.body}>پس از اتصال سرویس، ابتدا هزینه و درخواست استعلام را تأیید می‌کنید. شرکت اعتبارسنجی کد را به موبایل شما ارسال می‌کند؛ این کد با کد ورود به چارخونه متفاوت است.</Text>
        <Text accessibilityRole="alert" style={styles.body}>
          {error || failed ? "وضعیت سرویس در دسترس نیست." :
            unavailable ? "سرویس ارسال کد شرکت اعتبارسنجی هنوز متصل نیست." :
            loading || applicationId ? "در حال بررسی وضعیت سرویس…" : "درخواست تأمین مالی ثبت نشده است."}
        </Text>
        <AppButton variant="primary" disabled style={styles.disabled}>ارسال کد اعتبارسنجی (غیرفعال)</AppButton>
        <AppTextField label="کد پیامک شرکت اعتبارسنجی" editable={false} value="" />
        <AppButton variant="primary" disabled style={styles.disabled}>تأیید کد (غیرفعال)</AppButton>
        <Text style={styles.body}>فعلاً هیچ کد، استعلام یا هزینه‌ای از این صفحه ثبت نمی‌شود.</Text>
      </View>
      <AppButton onPress={() => router.replace("/(tenant)/financing-under-review")}>بازگشت به درخواست</AppButton>
    </ScrollView>
  </SafeAreaView>;
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  content: { padding: 18, gap: 16 },
  card: { backgroundColor: colors.surface, borderRadius: radii.lg, padding: 18, gap: 14 },
  title: { color: colors.primary, fontFamily: fonts.semibold, fontSize: 17, textAlign: "right", writingDirection: "rtl" },
  body: { color: colors.text, fontFamily: fonts.regular, fontSize: 13, lineHeight: 22, textAlign: "right", writingDirection: "rtl" },
  disabled: { opacity: 0.45 },
});

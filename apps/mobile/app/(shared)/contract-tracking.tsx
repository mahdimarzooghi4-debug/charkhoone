import { useEffect, useRef, useState } from "react";
import { ScrollView, StyleSheet, Text, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { useRouter } from "expo-router";
import { AppHeader } from "@/components/AppHeader";
import { AppButton } from "@/components/AppButton";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { activateMobileAccount, ensureMobileCustomerDraft, getMobileContractRegistration } from "@/api/mobileApi";
import { applicationStatusLabel, registrationStatusLabel, type ContractRegistration } from "@/api/contractRegistrationData";
import { colors, fonts, radii } from "@/theme";

export default function ContractTrackingScreen() {
  const router = useRouter();
  const { status, apiRequest } = useMobileAuth();
  const [data, setData] = useState<ContractRegistration | null>(null);
  const [role, setRole] = useState<"Tenant" | "Owner" | null>(null);
  const [confirmed, setConfirmed] = useState(false);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const locked = useRef(false);
  const sessionGeneration = useRef(0);

  useEffect(() => {
    sessionGeneration.current += 1;
    const generation = sessionGeneration.current;
    setData(null); setError(""); setConfirmed(false); setBusy(false); locked.current = false;
    if (status === "unauthenticated" || status === "config-error") {
      router.replace("/(auth)/login");
      return;
    }
    if (status !== "authenticated") return;
    const controller = new AbortController();
    activateMobileAccount(apiRequest)
      .then(() => controller.signal.aborted ? null : getMobileContractRegistration(apiRequest, controller.signal))
      .then(value => { if (!controller.signal.aborted && generation === sessionGeneration.current && value) setData(value); })
      .catch(() => { if (!controller.signal.aborted && generation === sessionGeneration.current) setError("دریافت وضعیت قرارداد ناموفق بود."); });
    return () => { controller.abort(); sessionGeneration.current += 1; };
  }, [router, status, apiRequest, attempt]);

  async function createDraft() {
    if (status !== "authenticated" || role !== "Tenant" || !confirmed || !data?.canCreateDraft || locked.current) return;
    locked.current = true;
    const generation = sessionGeneration.current;
    setBusy(true); setError("");
    try {
      await ensureMobileCustomerDraft(apiRequest);
      if (generation === sessionGeneration.current) setAttempt(value => value + 1);
    } catch {
      if (generation === sessionGeneration.current) setError("ثبت پیش‌نویس تأیید نشد. ابتدا وضعیت درخواست را دوباره بررسی کنید.");
    } finally {
      if (generation === sessionGeneration.current) { setBusy(false); locked.current = false; setConfirmed(false); }
    }
  }

  return <SafeAreaView style={styles.safe}>
    <AppHeader title="ثبت و پیگیری قرارداد" />
    <ScrollView contentContainerStyle={styles.content}>
      {status === "authenticated" ? <>
        <View style={styles.card}>
          <Text style={styles.title}>نقش شما در قرارداد</Text>
          <AppButton variant={role === "Tenant" ? "primary" : "outline"} onPress={() => {setRole("Tenant");setConfirmed(false);}}>مستأجر</AppButton>
          <AppButton variant={role === "Owner" ? "primary" : "outline"} onPress={() => {setRole("Owner");setConfirmed(false);}}>مالک</AppButton>
          {role === "Owner" ? <><Text style={styles.body}>فقط قراردادهای معتبر متصل به حساب شما قابل مشاهده است.</Text><AppButton onPress={() => router.push("/(shared)/contracts")}>قراردادهای ثبت‌شده من</AppButton></> : null}
        </View>
        {data ? <View style={styles.card}>
          <Text style={styles.title}>{registrationStatusLabel(data.registrationStatus)}</Text>
          <Text style={styles.body}>تطبیق شماره موبایل و کد ملی: {data.identityVerified ? "تأیید شده" : "تأیید نشده"}</Text>
          {data.application ? <Text style={styles.body}>وضعیت درخواست: {applicationStatusLabel(data.application.status)}</Text> : null}
          {data.contractId ? <AppButton onPress={() => router.push({pathname:"/(tenant)/payments",params:{contractId:data.contractId!}})}>وضعیت قرارداد ثبت‌شده</AppButton> : null}
          {data.application?.status === "PlanSelectionPending" ? <AppButton onPress={() => router.push("/(tenant)/financing-plans")}>انتخاب طرح تأمین مالی</AppButton> : null}
          {!data.canLookupContract ? <Text style={styles.body}>استعلام رسمی خودنویس هنوز فعال نیست. پیش‌نویس به معنای ثبت قرارداد یا ایجاد تعهد مالی نیست.</Text> : null}
          {role === "Tenant" && data.canCreateDraft ? <>
            <AppButton variant="outline" disabled={busy} onPress={() => setConfirmed(value => !value)}>{confirmed ? "✓ ایجاد پیش‌نویس بدون تعهد مالی را می‌پذیرم" : "ایجاد پیش‌نویس بدون تعهد مالی را می‌پذیرم"}</AppButton>
            <AppButton disabled={!confirmed || busy} onPress={() => void createDraft()}>{busy ? "در حال ثبت…" : "ایجاد پیش‌نویس درخواست"}</AppButton>
          </> : null}
        </View> : !error ? <Text style={styles.state}>در حال دریافت وضعیت…</Text> : null}
        {error ? <View style={styles.card}><Text accessibilityRole="alert" style={styles.body}>{error}</Text>
          <AppButton variant="outline" onPress={() => setAttempt(value => value + 1)}>بررسی دوباره وضعیت</AppButton></View> : null}
      </> : <Text style={styles.state}>در حال بررسی ورود…</Text>}
    </ScrollView>
  </SafeAreaView>;
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  content: { padding: 16, paddingBottom: 32, gap: 12 },
  card: { backgroundColor: colors.surface, borderRadius: radii.lg, padding: 16, gap: 12 },
  title: { color: colors.text, fontSize: 15, fontFamily: fonts.semibold, textAlign: "right", writingDirection: "rtl" },
  body: { color: colors.text, fontSize: 12, fontFamily: fonts.regular, lineHeight: 20, textAlign: "right", writingDirection: "rtl" },
  state: { color: colors.page, fontSize: 12, fontFamily: fonts.regular, textAlign: "right", writingDirection: "rtl" },
});

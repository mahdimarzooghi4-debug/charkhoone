import { useEffect, useState } from "react";
import { Pressable, ScrollView, StyleSheet, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { useRouter } from "expo-router";
import { BrandLogo } from "@/components/BrandLogo";
import { FigmaSvg } from "@/components/FigmaSvg";
import { PrimaryNavigation } from "@/components/PrimaryNavigation";
import { applicationStatusLabel } from "@/api/contractRegistrationData";
import { contractLifecycleLabel } from "@/api/contractFundingData";
import { financialStatusLabel } from "@/api/financialActivityData";
import { MobileNotifications } from "@/components/MobileNotifications";
import { figmaAssets } from "@/figmaAssets";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import {
  activateMobileAccount,
  formatRial,
  getMobileBootstrap,
  type MobileBootstrapResponse,
} from "@/api/mobileApi";
import { colors, fonts, radii } from "@/theme";

function SummaryCard({ title, value, icon }: { title: string; value: string; icon: string }) {
  return <View style={styles.summaryCard}>
    <View style={styles.summaryIcon}><FigmaSvg uri={icon} width={21} height={21} tintColor={colors.primary} /></View>
    <Text style={styles.summaryTitle}>{title}</Text>
    <Text style={styles.summaryValue}>{value}</Text>
  </View>;
}

function Shortcut({ icon, label, onPress }: { icon: string; label: string; onPress: () => void }) {
  return <Pressable accessibilityRole="button" style={styles.shortcut} onPress={onPress}>
    <View style={styles.shortcutIconWrap}><FigmaSvg uri={icon} width={24} height={24} tintColor={colors.primary} /></View>
    <Text style={styles.shortcutLabel}>{label}</Text>
    <Text style={styles.arrow} accessibilityElementsHidden importantForAccessibility="no">‹</Text>
  </Pressable>;
}

function formatDue(value: string) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  return new Intl.DateTimeFormat("fa-IR-u-ca-persian", {
    year: "numeric",
    month: "short",
    day: "numeric",
    timeZone: "Asia/Tehran",
  }).format(date);
}

export default function TenantHomeScreen() {
  const router = useRouter();
  const { status, apiRequest } = useMobileAuth();
  const [bootstrap, setBootstrap] = useState<MobileBootstrapResponse | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    if (status === "unauthenticated" || status === "config-error") {
      router.replace("/(auth)/login");
      return;
    }
    if (status !== "authenticated") return;

    let active = true;
    setLoadError(null);
    activateMobileAccount(apiRequest)
      .then(() => getMobileBootstrap(apiRequest))
      .then((value) => {
        if (!active) return;
        setBootstrap(value);
        setLoadError(null);
      })
      .catch((error: unknown) => {
        if (!active) return;
        setLoadError(error instanceof Error ? error.message : "mobile_bootstrap_failed");
      });

    return () => {
      active = false;
    };
  }, [apiRequest, router, status, retry]);

  const latestContract = bootstrap?.contracts[0] ?? null;
  const nextPayment = bootstrap?.payments.find((payment) =>
    payment.status !== "Succeeded" && payment.status !== "Reversed",
  ) ?? null;

  const unavailable = loadError ? "در دسترس نیست" : "در حال دریافت…";
  const applicationValue = bootstrap ? (bootstrap.latestCreditApplication ? applicationStatusLabel(bootstrap.latestCreditApplication.status) : "ثبت نشده") : unavailable;
  const contractValue = bootstrap ? (latestContract ? contractLifecycleLabel(latestContract.status) : "ثبت نشده") : unavailable;
  const paymentValue = bootstrap ? (nextPayment ? formatRial(nextPayment.amountRial) : "پرداختی در انتظار نیست") : unavailable;
  const paymentNote = nextPayment ? `سررسید: ${formatDue(nextPayment.dueAtUtc)} · ${financialStatusLabel(nextPayment.status)}` : "";
  const contractCount = bootstrap ? bootstrap.contracts.length.toLocaleString("fa-IR") : unavailable;

  const openApplicationStatus = () => {
    const application = bootstrap?.latestCreditApplication;
    if (!application) return;

    if (application.status === "PlanSelectionPending") {
      router.push("/(tenant)/financing-plans");
      return;
    }

    if (application.status === "ApprovedFunded") {
      router.push("/(tenant)/financing-approved");
      return;
    }

    if (application.status === "Rejected") {
      router.push("/(tenant)/financing-not-approved");
      return;
    }

    router.push("/(tenant)/financing-under-review");
  };

  return (
    <SafeAreaView style={styles.safe}>
      <View style={styles.header}>
        <MobileNotifications data={bootstrap} />
        <BrandLogo />
      </View>
      <ScrollView contentContainerStyle={styles.scroll} showsVerticalScrollIndicator={false}>
        <View style={styles.greeting}>
          <Text style={styles.greetingTitle}>سلام، به چارخونه خوش آمدید</Text>
          <Text style={styles.greetingNote}>قراردادها و امور مالی خود را مدیریت کنید.</Text>
        </View>
        {loadError ? <View style={styles.errorCard}><Text style={styles.errorTitle}>دریافت اطلاعات حساب ناموفق بود.</Text><Pressable accessibilityRole="button" onPress={() => setRetry(value => value + 1)} style={styles.retry}><Text style={styles.retryText}>تلاش دوباره</Text></Pressable></View> : null}
        <View style={styles.summaryGrid}>
          <View style={styles.summaryRow}>
            <SummaryCard title="آخرین درخواست تأمین مالی" value={applicationValue} icon={figmaAssets.file} />
            <SummaryCard title="وضعیت قرارداد" value={contractValue} icon={figmaAssets.fileText} />
          </View>
          <View style={styles.summaryRow}>
            <SummaryCard title={nextPayment?.kind === "OwnerPayment" ? "دریافت بعدی" : "پرداخت بعدی"} value={paymentValue} icon={figmaAssets.creditCard} />
            <SummaryCard title="قراردادهای من" value={contractCount} icon={figmaAssets.home} />
          </View>
          {paymentNote ? <Text style={styles.greetingNote}>{paymentNote}</Text> : null}
        </View>
        <Text style={styles.sectionTitle}>دسترسی سریع</Text>
        <View style={styles.actionCard}>
          <Shortcut icon={figmaAssets.fileText} label="ثبت و پیگیری قرارداد" onPress={() => router.push("/(shared)/contract-tracking")} />
          <Shortcut icon={figmaAssets.file} label="طرح‌های تأمین مالی" onPress={() => router.push("/(tenant)/financing-plans")} />
          <Shortcut icon={figmaAssets.home} label="املاک من" onPress={() => router.push("/(shared)/properties")} />
          <Shortcut icon={figmaAssets.calculator} label="ماشین‌حساب رهن" onPress={() => router.push("/(tenant)/rent-estimate")} />
          <Shortcut icon={figmaAssets.creditCard} label="طرح‌های عضویت و وضعیت خرید" onPress={() => router.push("/(tenant)/membership-status")} />
          {bootstrap?.latestCreditApplication ? <Shortcut icon={figmaAssets.file} label="جزئیات درخواست تأمین مالی" onPress={openApplicationStatus} /> : null}
        </View>
      </ScrollView>
      <PrimaryNavigation active="home" />
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  header: { minHeight: 62, paddingHorizontal: 20, flexDirection: "row", direction: "ltr", alignItems: "center", justifyContent: "space-between" },
  greeting: { gap: 4, paddingBottom: 4 },
  greetingTitle: { color: colors.page, fontFamily: fonts.bold, fontSize: 21, writingDirection: "rtl", textAlign: "right" },
  greetingNote: { color: "#D2DFDB", fontFamily: fonts.regular, fontSize: 12, writingDirection: "rtl", textAlign: "right", lineHeight: 20 },
  scroll: { paddingHorizontal: 16, paddingTop: 16, paddingBottom: 22, gap: 14 },
  errorCard: { backgroundColor: "#FEE2E2", borderRadius: radii.md, padding: 14 },
  errorTitle: { color: "#991B1B", fontFamily: fonts.semibold, fontSize: 13, textAlign: "right", writingDirection: "rtl" },
  retry: { alignSelf: "flex-end", paddingVertical: 8, paddingHorizontal: 10 },
  retryText: { color: "#991B1B", fontFamily: fonts.bold, fontSize: 13 },
  summaryGrid: { gap: 10 },
  summaryRow: { flexDirection: "row", direction: "ltr", gap: 10 },
  summaryCard: { flex: 1, minHeight: 112, backgroundColor: colors.surface, borderRadius: radii.lg, padding: 12, gap: 6, alignItems: "flex-end" },
  summaryIcon: { width: 33, height: 33, borderRadius: 10, backgroundColor: colors.infoSoft, alignItems: "center", justifyContent: "center" },
  summaryTitle: { color: "#55635E", fontFamily: fonts.medium, fontSize: 12, textAlign: "right", writingDirection: "rtl" },
  summaryValue: { width: "100%", color: colors.primary, fontFamily: fonts.bold, fontSize: 13, textAlign: "right", writingDirection: "rtl" },
  sectionTitle: { color: colors.page, fontFamily: fonts.bold, fontSize: 17, textAlign: "right", writingDirection: "rtl" },
  actionCard: { gap: 8 },
  shortcut: { minHeight: 61, backgroundColor: colors.surface, borderRadius: radii.md, borderWidth: 1, borderColor: colors.accent, padding: 10, gap: 12, flexDirection: "row-reverse", direction: "ltr", alignItems: "center" },
  shortcutIconWrap: { width: 38, height: 38, borderRadius: 10, backgroundColor: colors.accentSoft, alignItems: "center", justifyContent: "center" },
  shortcutLabel: { flex: 1, color: colors.primary, fontFamily: fonts.semibold, fontSize: 13, textAlign: "right", writingDirection: "rtl" },
  arrow: { fontSize: 25, color: colors.primary },
});

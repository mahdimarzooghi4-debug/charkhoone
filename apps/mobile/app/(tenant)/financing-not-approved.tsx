import { useEffect } from "react";
import { ScrollView, StyleSheet, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { useRouter } from "expo-router";
import { AppButton } from "@/components/AppButton";
import { applicationStatusLabel, bankApprovalStatusLabel } from "@/api/contractRegistrationData";
import { AppHeader } from "@/components/AppHeader";
import { useMobileBootstrap } from "@/api/useMobileBootstrap";
import { formatRial } from "@/api/mobileApi";
import { colors, fonts, radii } from "@/theme";

function Row({ label, value }: { label: string; value: string }) {
  return (
    <View style={styles.row}>
      <Text selectable style={styles.value}>{value}</Text>
      <Text style={styles.label}>{label}</Text>
    </View>
  );
}

export default function FinancingNotApprovedScreen() {
  const router = useRouter();
  const { status, data, error, loading } = useMobileBootstrap();
  const application = data?.latestCreditApplication ?? null;
  const plan = application?.selectedPlan ?? null;
  const approval = application?.bankApproval ?? null;
  const rejected = application?.status === "Rejected";

  useEffect(() => {
    if (status === "unauthenticated" || status === "config-error") {
      router.replace("/(auth)/login");
    }
  }, [router, status]);

  return (
    <SafeAreaView style={styles.safe}>
      <AppHeader title="وضعیت درخواست" />
      <ScrollView contentContainerStyle={styles.content} showsVerticalScrollIndicator={false}>
        {loading ? <Text style={styles.stateText}>در حال دریافت نتیجه…</Text> : null}

        {error ? (
          <View style={styles.errorCard}>
            <Text style={styles.errorTitle}>دریافت نتیجه ناموفق بود</Text>
            <Text style={styles.errorText}>لطفاً دوباره تلاش کنید.</Text>
          </View>
        ) : null}

        {!loading && !error && !rejected ? (
          <View style={styles.card}>
            <Text style={styles.cardTitle}>نتیجه رد درخواست ثبت نشده است</Text>
            <Text style={styles.body}>
              برای بررسی وضعیت، به صفحه درخواست خود مراجعه کنید.
            </Text>
            {application ? <Row label="وضعیت فعلی" value={applicationStatusLabel(application.status)} /> : null}
          </View>
        ) : null}

        {rejected && application ? (
          <>
            <View style={styles.hero}>
              <View style={styles.badge}><Text style={styles.badgeText}>رد شده</Text></View>
              <Text style={styles.heroTitle}>درخواست تأمین مالی پذیرفته نشد</Text>
              <Text style={styles.heroText}>
                جزئیات ثبت‌شده درخواست را در ادامه ببینید.
              </Text>
            </View>

            <View style={styles.card}>
              <Text style={styles.cardTitle}>درخواست</Text>

              {plan ? (
                <>
                  <Row label="طرح انتخاب‌شده" value={plan.title} />

                  <Row label="نسخه" value={plan.version} />
                </>
              ) : null}
            </View>

            {approval ? (
              <View style={styles.reasonCard}>
                <Text style={styles.reasonTitle}>نتیجه بررسی بانک</Text>
                <Row label="وضعیت" value={bankApprovalStatusLabel(approval.status)} />

                <Row label="حداکثر واجد شرایط" value={formatRial(approval.maximumEligibleLoanRial)} />
                {approval.approvedLoanRial ? (
                  <Row label="مبلغ تأییدشده" value={formatRial(approval.approvedLoanRial)} />
                ) : null}
                {approval.reasonCode ? (
                  <Text style={styles.body}>برای توضیح علت، با پشتیبانی تماس بگیرید.</Text>
                ) : (
                  <Text style={styles.body}>علت رد درخواست ثبت نشده است.</Text>
                )}
              </View>
            ) : (
              <View style={styles.card}>
                <Text style={styles.cardTitle}>نتیجه بررسی بانک ثبت نشده است</Text>
                <Text style={styles.body}>
                  ممکن است درخواست قبل از بررسی بانک رد شده باشد.
                </Text>
              </View>
            )}

            <View style={styles.notice}>
              <Text style={styles.noticeText}>
                برای دریافت توضیحات بیشتر با پشتیبانی تماس بگیرید.
              </Text>
            </View>
          </>
        ) : null}

        <AppButton onPress={() => router.replace("/(tenant)/home")}>بازگشت به خانه</AppButton>
        <AppButton variant="outline" onPress={() => router.replace("/(shared)/contracts")}>مشاهده قراردادها</AppButton>
      </ScrollView>
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  content: { paddingHorizontal: 16, paddingTop: 18, paddingBottom: 36, gap: 14 },
  stateText: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, textAlign: "right", writingDirection: "rtl" },
  errorCard: { backgroundColor: "#FEE2E2", borderRadius: radii.md, padding: 14, gap: 6 },
  errorTitle: { color: "#991B1B", fontFamily: fonts.semibold, fontSize: 13, textAlign: "right", writingDirection: "rtl" },
  errorText: { color: "#991B1B", fontFamily: fonts.regular, fontSize: 11, textAlign: "right" },
  hero: { backgroundColor: colors.surface, borderRadius: radii.lg, padding: 18, gap: 10, alignItems: "flex-end" },
  badge: { backgroundColor: "#FEE2E2", borderRadius: radii.sm, paddingHorizontal: 10, paddingVertical: 5 },
  badgeText: { color: "#991B1B", fontFamily: fonts.semibold, fontSize: 11 },
  heroTitle: { width: "100%", color: colors.text, fontFamily: fonts.bold, fontSize: 18, textAlign: "right", writingDirection: "rtl" },
  heroText: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, lineHeight: 20, textAlign: "right", writingDirection: "rtl" },
  card: { backgroundColor: colors.surface, borderWidth: 1, borderColor: colors.border, borderRadius: radii.lg, padding: 16, gap: 11 },
  reasonCard: { backgroundColor: "#FFF7F7", borderWidth: 1, borderColor: "#FECACA", borderRadius: radii.lg, padding: 16, gap: 11 },
  cardTitle: { color: colors.text, fontFamily: fonts.semibold, fontSize: 14, textAlign: "right", writingDirection: "rtl" },
  reasonTitle: { color: "#991B1B", fontFamily: fonts.semibold, fontSize: 14, textAlign: "right", writingDirection: "rtl" },
  row: { flexDirection: "row", alignItems: "center", justifyContent: "space-between", gap: 12 },
  label: { color: colors.muted, fontFamily: fonts.regular, fontSize: 11, textAlign: "right", writingDirection: "rtl" },
  value: { flex: 1, color: colors.text, fontFamily: fonts.medium, fontSize: 11, textAlign: "left" },
  body: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, lineHeight: 20, textAlign: "right", writingDirection: "rtl" },
  notice: { backgroundColor: colors.successSoft, borderRadius: radii.md, padding: 13 },
  noticeText: { color: colors.primary, fontFamily: fonts.regular, fontSize: 11, lineHeight: 18, textAlign: "right", writingDirection: "rtl" },
});

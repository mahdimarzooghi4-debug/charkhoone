import { useEffect, useRef, useState } from "react";
import { Pressable, ScrollView, StyleSheet, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { useRouter } from "expo-router";
import { AppHeader } from "@/components/AppHeader";
import { AppButton } from "@/components/AppButton";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { activateMobileAccount, ensureMobileCustomerDraft, getMobileContractRegistration } from "@/api/mobileApi";
import { applicationStatusLabel, registrationStatusLabel, type ContractRegistration } from "@/api/contractRegistrationData";
import { ContractPdfPicker } from "@/pdf/ContractPdfPicker";
import { contractLabels, type ContractDraft } from "@/pdf/contractPdfTypes";
import { contractReviewRows } from "@/pdf/contractReviewData";
import { colors, fonts, radii } from "@/theme";

type Role = "Tenant" | "Owner";

export default function ContractTrackingScreen() {
  const router = useRouter();
  const { status, apiRequest } = useMobileAuth();
  const [data, setData] = useState<ContractRegistration | null>(null);
  const [role, setRole] = useState<Role | null>(null);
  const [draft, setDraft] = useState<ContractDraft | null>(null);
  const [pdfError, setPdfError] = useState("");
  const [readerRevision, setReaderRevision] = useState(0);
  const readerVersion = useRef(0);
  const mounted = useRef(true);
  const [confirmed, setConfirmed] = useState(false);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const locked = useRef(false);
  const sessionGeneration = useRef(0);
  // Keep only the accepted draft ID while re-reading the account. No local PDF
  // content is sent to the draft endpoint or persisted in the native app.
  const expectedDraftId = useRef<string | null>(null);

  function resetReader() {
    const revision = ++readerVersion.current;
    setReaderRevision(revision); setDraft(null); setPdfError("");
  }

  useEffect(() => {
    if (status !== "authenticated") {
      setRole(null); setDraft(null); setPdfError(""); setConfirmed(false);
      expectedDraftId.current = null;
      setReaderRevision(++readerVersion.current);
    }
  }, [status]);
  useEffect(() => { mounted.current = true; return () => { mounted.current = false; }; }, []);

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
      .then(value => {
        if (controller.signal.aborted || generation !== sessionGeneration.current || !value) return;
        if (expectedDraftId.current && value.application?.creditApplicationId !== expectedDraftId.current) {
          setError("وضعیت پیش‌نویس هنوز تأیید نشده است. دوباره بررسی کنید.");
          return;
        }
        expectedDraftId.current = null;
        setData(value);
      })
      .catch(() => { if (!controller.signal.aborted && generation === sessionGeneration.current) setError("دریافت وضعیت قرارداد ناموفق بود."); });
    return () => { controller.abort(); sessionGeneration.current += 1; };
  }, [router, status, apiRequest, attempt]);

  function selectRole(next: Role) {
    if (locked.current || next === role) return;
    setRole(next); setConfirmed(false); resetReader();
  }

  function readPdf(value: ContractDraft) {
    if (!mounted.current || status !== "authenticated" || !role || readerRevision !== readerVersion.current) return;
    // Unmount the reader after review; late messages from the old reader cannot
    // overwrite a newer role/file selection.
    readerVersion.current += 1;
    setDraft(value); setPdfError("");
  }

  async function createDraft() {
    if (status !== "authenticated" || role !== "Tenant" || !confirmed || !data?.canCreateDraft || error || expectedDraftId.current || locked.current) return;
    locked.current = true;
    const generation = sessionGeneration.current;
    setBusy(true); setError("");
    try {
      const saved = await ensureMobileCustomerDraft(apiRequest);
      if (generation === sessionGeneration.current) {
        expectedDraftId.current = saved.creditApplicationId;
        setAttempt(value => value + 1);
      }
    } catch {
      if (generation === sessionGeneration.current) setError("ثبت پیش‌نویس تأیید نشد. ابتدا وضعیت درخواست را دوباره بررسی کنید.");
    } finally {
      if (generation === sessionGeneration.current) { setBusy(false); locked.current = false; setConfirmed(false); }
    }
  }

  return <SafeAreaView style={styles.safe}>
    <AppHeader title="ثبت و پیگیری قرارداد" />
    <ScrollView contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled">
      {status === "authenticated" ? <>
        <View style={styles.card}>
          <Text style={styles.title}>نقش شما در قرارداد</Text>
          <View style={styles.roleRow} accessibilityRole="radiogroup">
            {(["Owner", "Tenant"] as const).map(value => <Pressable key={value}
              accessibilityRole="radio" accessibilityState={{ checked: role === value, disabled: busy }} disabled={busy}
              onPress={() => selectRole(value)} style={[styles.role, role === value && styles.roleSelected]}>
              <Text style={[styles.roleLabel, role === value && styles.roleLabelSelected]}>{value === "Owner" ? "مالک" : "مستأجر"}</Text>
            </Pressable>)}
          </View>
          {!role && <Text style={styles.body}>برای ادامه، نقش خود را انتخاب کنید.</Text>}
        </View>

        {role ? <>
          {draft === null ? <View style={styles.card}>
            <Text style={styles.title}>انتخاب فایل قرارداد</Text>
            <Text style={styles.body}>فایل PDF اصلی قرارداد را از خودنویس دریافت کنید. اطلاعات فایل روی همین دستگاه خوانده می‌شود و ارسال نخواهد شد.</Text>
            {pdfError ? <>
              <Text accessibilityRole="alert" style={styles.error}>{pdfError}</Text>
              <AppButton variant="outline" onPress={resetReader}>تلاش دوباره برای خواندن فایل</AppButton>
            </> : <ContractPdfPicker key={readerRevision} onRead={readPdf} onReaderError={() => {
              if (mounted.current && readerRevision === readerVersion.current) setPdfError("خواندن فایل ناموفق بود. دوباره تلاش کنید.");
            }} />}
          </View> : <View style={styles.card}>
            <Text style={styles.title}>اطلاعات استخراج‌شده از قرارداد</Text>
            <Text style={styles.body}>اطلاعات را با فایل اصلی تطبیق دهید. اصالت قرارداد هنوز بررسی نشده و این اطلاعات ثبت یا ارسال نشده است.</Text>
            {contractReviewRows(draft).map(row => <View key={row.field} style={styles.field}>
              <Text style={styles.fieldLabel}>{contractLabels[row.field]}</Text>
              <Text selectable style={row.page === null ? styles.missing : styles.fieldValue}>{row.value || "در فایل پیدا نشد"}</Text>
              {row.page !== null && <Text style={styles.source}>صفحه {row.page}</Text>}
            </View>)}
            {!draft.trackingCode && <Text style={styles.notice}>کد رهگیری ۱۳ رقمی معتبر در فایل پیدا نشد. فایل اصلی خودنویس را دوباره بررسی کنید.</Text>}
            <AppButton variant="outline" onPress={resetReader} disabled={busy}>انتخاب فایل دیگر</AppButton>
          </View>}

          <View style={styles.card}>
            <Text style={styles.title}>وضعیت ثبت قرارداد</Text>
            {data ? <>
              <View style={styles.field}>
                <Text style={styles.fieldLabel}>تطبیق شماره موبایل و کد ملی</Text>
                <Text style={styles.fieldValue}>{data.identityVerified ? "تأیید شده" : "تأیید نشده"}</Text>
              </View>
              {role === "Tenant" && <View style={styles.field}>
                <Text style={styles.fieldLabel}>وضعیت ثبت رسمی قرارداد</Text>
                <Text style={styles.fieldValue}>{registrationStatusLabel(data.registrationStatus)}</Text>
              </View>}
            </> : !error && <Text style={styles.body}>در حال دریافت وضعیت…</Text>}
            <Text style={styles.notice}>ثبت قطعی قرارداد پس از تطبیق هویت و بررسی رسمی خودنویس انجام می‌شود. این بررسی هنوز از داخل برنامه در دسترس نیست.</Text>
            {role === "Owner" && <>
              <Text style={styles.body}>می‌توانید اطلاعات فایل را بررسی کنید و قراردادهایی را که قبلاً به حساب شما متصل شده‌اند، ببینید. ثبت درخواست جدید مالک در این مرحله در دسترس نیست.</Text>
              <AppButton variant="primary" onPress={() => router.push("/(shared)/contracts")}>قراردادهای ثبت‌شده من</AppButton>
            </>}
          </View>

          {role === "Tenant" && data ? <View style={styles.card}>
            <Text style={styles.title}>درخواست تأمین مالی</Text>
            {data.application ? <>
              <View style={styles.field}>
                <Text style={styles.fieldLabel}>وضعیت درخواست</Text>
                <Text style={styles.fieldValue}>{applicationStatusLabel(data.application.status)}</Text>
              </View>
              {data.application.status === "Draft" && <Text style={styles.body}>پیش‌نویس درخواست ثبت شده است. فایل قرارداد در این مرحله ذخیره نشده و تعهد مالی ایجاد نشده است.</Text>}
            </> : <Text style={styles.body}>درخواستی برای این حساب ثبت نشده است.</Text>}
            {data.contractId && <AppButton variant="primary" onPress={() => router.push({pathname:"/(tenant)/payments",params:{contractId:data.contractId!}})}>وضعیت قرارداد ثبت‌شده</AppButton>}
            {data.application?.status === "PlanSelectionPending" && <AppButton variant="primary" onPress={() => router.push("/(tenant)/financing-plans")}>انتخاب طرح تأمین مالی</AppButton>}
            {(data.application?.status === "ExternalChecksPending" || data.application?.status === "ExternalCheckIndeterminate") &&
              <AppButton variant="outline" onPress={() => router.push("/(tenant)/credit-verification")}>اعتبارسنجی</AppButton>}
            {data.canCreateDraft && <>
              <Text style={styles.body}>می‌توانید پیش‌نویس درخواست تأمین مالی ایجاد کنید؛ فایل و اطلاعات قرارداد در این مرحله ذخیره نمی‌شود.</Text>
              <Pressable accessibilityRole="checkbox" accessibilityState={{ checked: confirmed, disabled: busy || !!error }} disabled={busy || !!error}
                onPress={() => setConfirmed(value => !value)} style={styles.consent}>
                <Text style={[styles.body, styles.consentLabel]}>ایجاد پیش‌نویس بدون تعهد مالی را می‌پذیرم.</Text>
                <View style={[styles.checkbox, confirmed && styles.checked]}>
                  {confirmed && <Text style={styles.checkmark}>✓</Text>}
                </View>
              </Pressable>
              <AppButton variant="primary" disabled={!confirmed || busy || !!error} onPress={() => void createDraft()}>{busy ? "در حال ثبت…" : "ایجاد پیش‌نویس درخواست تأمین مالی"}</AppButton>
            </>}
          </View> : null}
          {error ? <View style={styles.card}><Text accessibilityRole="alert" style={styles.error}>{error}</Text>
            <AppButton variant="outline" onPress={() => setAttempt(value => value + 1)}>بررسی دوباره وضعیت</AppButton></View> : null}
          <AppButton variant="outline" onPress={() => router.push("/(shared)/contracts")}>بازگشت به قراردادها</AppButton>
        </> : null}
      </> : <Text style={styles.state}>در حال بررسی ورود…</Text>}
    </ScrollView>
  </SafeAreaView>;
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  content: { padding: 16, paddingBottom: 32, gap: 12 },
  card: { backgroundColor: colors.surface, borderRadius: radii.lg, padding: 16, gap: 12 },
  title: { color: colors.text, fontSize: 16, fontFamily: fonts.semibold, textAlign: "right", writingDirection: "rtl" },
  body: { color: colors.text, fontSize: 13, fontFamily: fonts.regular, lineHeight: 22, textAlign: "right", writingDirection: "rtl" },
  roleRow: { flexDirection: "row", gap: 10 },
  role: { flex: 1, minHeight: 48, borderColor: colors.border, borderWidth: 1, borderRadius: radii.md, alignItems: "center", justifyContent: "center" },
  roleSelected: { backgroundColor: colors.primary, borderColor: colors.primary },
  roleLabel: { fontSize: 15, fontFamily: fonts.semibold, color: colors.primary },
  roleLabelSelected: { color: colors.surface },
  field: { borderBottomWidth: 1, borderBottomColor: colors.border, paddingBottom: 10, gap: 4 },
  fieldLabel: { fontSize: 12, color: "#58656A", fontFamily: fonts.medium, textAlign: "right", writingDirection: "rtl" },
  fieldValue: { color: colors.text, fontSize: 15, fontFamily: fonts.semibold, lineHeight: 23, textAlign: "right", writingDirection: "rtl" },
  missing: { color: "#687780", fontSize: 13, fontFamily: fonts.regular, textAlign: "right", writingDirection: "rtl" },
  source: { color: "#687780", fontSize: 11, fontFamily: fonts.regular, textAlign: "right", writingDirection: "rtl" },
  notice: { color: colors.text, backgroundColor: colors.accentSoft, padding: 12, borderRadius: radii.md, fontSize: 12, fontFamily: fonts.regular, lineHeight: 21, textAlign: "right", writingDirection: "rtl" },
  consent: { flexDirection: "row", alignItems: "center", justifyContent: "space-between", gap: 10, minHeight: 44 },
  consentLabel: { flex: 1 },
  checkbox: { width: 22, height: 22, borderWidth: 1.5, borderColor: colors.primary, borderRadius: 5, alignItems: "center", justifyContent: "center" },
  checked: { backgroundColor: colors.primary },
  checkmark: { color: colors.surface, fontSize: 15, fontFamily: fonts.bold },
  error: { color: "#B91C1C", fontSize: 13, fontFamily: fonts.medium, lineHeight: 22, textAlign: "right", writingDirection: "rtl" },
  state: { color: colors.page, fontSize: 12, fontFamily: fonts.regular, textAlign: "right", writingDirection: "rtl" },
});

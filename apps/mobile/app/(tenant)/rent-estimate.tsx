import { useEffect, useRef, useState } from "react";
import { useRouter } from "expo-router";
import { Keyboard, Pressable, ScrollView, StyleSheet, TextInput, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { toPersianContractText } from "@/pdf/contractPdfTypes";
import { SafeAreaView } from "react-native-safe-area-context";
import { BrandLogo } from "@/components/BrandLogo";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { getRentPolicy, type RentPolicy } from "@/api/rentEstimate";
import {
  buildFinancingInputs, getFinancingQuote, grades, formatToman,
  type Grade, type FinancingEstimate,
} from "@/api/financingEstimate";
import { colors, fonts, radii } from "@/theme";

const percent = (value: number) => value.toLocaleString("fa-IR", { maximumFractionDigits: 4 }) + "٪";

function Metric({ label, amount, emphasis = false }: { label: string; amount: string; emphasis?: boolean }) {
  return <View style={[styles.metric, emphasis && styles.emphasis]}>
    <Text style={styles.metricLabel}>{label}</Text>
    <Text style={[styles.metricAmount, emphasis && styles.emphasisAmount]}>{formatToman(amount)}</Text>
  </View>;
}

function FinancingResults({ quote }: { quote: FinancingEstimate }) {
  const difference = BigInt(quote.monthlyDifferenceRial);
  const maximum = BigInt(quote.maximumGradeLoanRial);
  const progress = maximum === 0n ? 0 : Number(BigInt(quote.estimatedLoanRial) * 10000n / maximum) / 100;
  return <View accessibilityLiveRegion="polite" style={styles.results}>
    <View style={styles.card}>
      <Text style={styles.heading}>برآورد شرایط تأمین مالی</Text>
      <Text style={styles.description}>سقف بر اساس رتبه فرضی؛ نه مبلغ مصوب بانک.</Text>
      <View style={styles.hero}>
        <Text style={styles.heroLabel}>مبلغ برآوردی تأمین مالی</Text>
        <Text style={styles.heroAmount}>{formatToman(quote.estimatedLoanRial)}</Text>
        <View style={styles.heroBadge}><Text style={styles.heroBadgeText}>{quote.creditSubGrade} · {percent(Number(quote.gradeRatio) * 100)}</Text></View>
        <View accessibilityRole="progressbar" accessibilityLabel="نسبت مبلغ برآوردی به سقف تأمین مالی"
          accessibilityValue={{ min: 0, max: 100, now: Math.round(progress) }} style={styles.track}>
          <View style={[styles.trackFill, { width: `${progress}%` }]} />
        </View>
        <View style={styles.range}>
          <View style={styles.rangeItem}><Text style={styles.rangeLabel}>حداقل ۳۰٪</Text><Text style={styles.rangeAmount}>{formatToman(quote.minimumGradeLoanRial)}</Text></View>
          <View style={styles.rangeItem}><Text style={styles.rangeLabel}>حداکثر ۵۵٪</Text><Text style={styles.rangeAmount}>{formatToman(quote.maximumGradeLoanRial)}</Text></View>
        </View>
      </View>
      <Metric label="رهن کامل معادل" amount={quote.fullDepositRial} />
      <Metric label="آورده مستأجر" amount={quote.tenantContributionRial} emphasis />
      <Metric label="معادل رهن اجاره" amount={quote.rentEquivalentRial} />
      <Metric label="پرداختی ماهانه مستأجر (فقط سود)" amount={quote.monthlyInterestRial} />
      <Text style={styles.hint}>ضریب اعمال‌شده: {percent(Number(quote.conversionRatio) * 100)} · مدت: {quote.termMonths} ماه</Text>
    </View>

    <View style={styles.card}>
      <View style={styles.sectionHeader}><Text style={styles.heading}>مقایسه پرداختی مستأجر</Text><Text style={styles.tag}>مستأجر</Text></View>
      <Metric label="اجاره فعلی ماهانه" amount={quote.monthlyRentRial} />
      <Metric label="سود ماهانه بانک" amount={quote.monthlyInterestRial} />
      <Metric label={difference >= 0n ? "کاهش پرداختی ماهانه" : "افزایش پرداختی ماهانه"} amount={(difference < 0n ? -difference : difference).toString()} emphasis />
      <Metric label="مجموع سود ۱۲ ماه" amount={quote.twelveMonthInterestRial} />
      <Text style={styles.notice}>اصل وام در پرداخت ماهانه محاسبه نشده است. اصل وام و نحوه بازپرداخت باید در قرارداد بانک مشخص شود.</Text>
    </View>

    <View style={styles.card}>
      <View style={styles.sectionHeader}><Text style={styles.heading}>برآورد دریافتی ماهانه مالک</Text><Text style={styles.tag}>مالک</Text></View>
      <Metric label="ناخالص دریافتی" amount={quote.ownerGrossRial} />
      <Metric label="کارمزد خدمات (۰٫۵٪)" amount={quote.ownerFeeRial} />
      <Metric label="خالص دریافتی مالک" amount={quote.ownerNetRial} emphasis />
      <Text style={styles.notice}>دریافتی مالک مستقل از سود بانکی مستأجر است. این برآورد به معنی پرداخت یا تسویه تأییدشده نیست.</Text>
    </View>
  </View>;
}

export default function RentEstimate() {
  const router = useRouter();
  const { status, apiRequest } = useMobileAuth();
  const [policy, setPolicy] = useState<RentPolicy | null>(null);
  const [quote, setQuote] = useState<FinancingEstimate | null>(null);
  const [cash, setCash] = useState("");
  const [rent, setRent] = useState("");
  const [grade, setGrade] = useState<Grade>("C3");
  const [rate, setRate] = useState("۲۳");
  const [error, setError] = useState("");
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [reload, setReload] = useState(0);
  const [showFormula, setShowFormula] = useState(false);
  const activeQuote = useRef<AbortController | null>(null);

  useEffect(() => {
    if (status === "unauthenticated" || status === "config-error") {
      router.replace("/(auth)/login"); return;
    }
    if (status !== "authenticated") return;
    const controller = new AbortController();
    let active = true;
    const timeout = setTimeout(() => controller.abort(), 10000);
    setPolicy(null); setQuote(null); setError(""); setLoading(true); setBusy(false);
    getRentPolicy(apiRequest, controller.signal).then(p => { if (active) setPolicy(p); })
      .catch(() => { if (active) setError("دریافت تنظیمات ماشین‌حساب ممکن نیست."); })
      .finally(() => { clearTimeout(timeout); if (active) setLoading(false); });
    return () => {
      active = false; clearTimeout(timeout); controller.abort();
      activeQuote.current?.abort(); activeQuote.current = null;
    };
  }, [status, apiRequest, router, reload]);

  const reset = () => { setQuote(null); setError(""); };
  async function calculate() {
    if (!policy || busy || activeQuote.current) return;
    reset();
    if (!buildFinancingInputs(policy, cash, rent, grade, rate)) {
      setError("مبلغ‌ها، رتبه یا نرخ سود در محدوده مجاز نیستند."); return;
    }
    Keyboard.dismiss();
    const controller = new AbortController();
    activeQuote.current = controller;
    const timeout = setTimeout(() => controller.abort(), 10000);
    setBusy(true);
    try {
      const data = await getFinancingQuote(apiRequest, policy, cash, rent, grade, rate, controller.signal);
      if (activeQuote.current === controller && !controller.signal.aborted) setQuote(data);
    } catch (reason) {
      if (activeQuote.current === controller) setError(reason instanceof Error && reason.message.includes(":400")
        ? "مبالغ خارج از تنظیمات فعلی‌اند. تنظیمات را دوباره دریافت کنید."
        : "محاسبه انجام نشد. دوباره تلاش کنید.");
    } finally {
      clearTimeout(timeout);
      if (activeQuote.current === controller) { activeQuote.current = null; setBusy(false); }
    }
  }

  if (status !== "authenticated") return null;
  return <SafeAreaView style={styles.safe}>
    <View style={styles.brand}><BrandLogo /></View>
    <View style={styles.header}>
      <Pressable accessibilityRole="button" onPress={() => router.replace("/(tenant)/home")} style={styles.back}><Text style={styles.backText}>بازگشت</Text></Pressable>
      <Text style={styles.title}>ماشین‌حساب رهن</Text>
    </View>
    <ScrollView contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled">
      <Text style={styles.heading}>برآورد رهن و تأمین مالی</Text>
      {loading && <Text accessibilityRole="text" style={styles.description}>در حال دریافت تنظیمات…</Text>}
      {policy && <View style={styles.card}>
        <Text style={styles.heading}>اطلاعات قرارداد</Text>
        <Text style={styles.description}>مبلغ‌ها، رتبه و نرخ فرضی را وارد کنید.</Text>
        <View style={styles.policy}>
          <Text style={styles.label}>ضریب تبدیل جاری</Text>
          <Text style={styles.metricAmount}>{percent(policy.conversionRatio * 100)}</Text>
        </View>
        <Text style={styles.label}>رهن نقدی (تومان)</Text>
        <TextInput accessibilityLabel="رهن نقدی به تومان" keyboardType="number-pad" value={toPersianContractText(cash)}
          editable={!busy} maxLength={24} onChangeText={value => { setCash(value); reset(); }} style={styles.input} />
        <Text style={styles.hint}>از {formatToman(String(policy.minDepositRial))} تا {formatToman(String(policy.maxDepositRial))}</Text>
        <Text style={styles.label}>اجاره ماهانه (تومان)</Text>
        <TextInput accessibilityLabel="اجاره ماهانه به تومان" keyboardType="number-pad" value={toPersianContractText(rent)}
          editable={!busy} maxLength={24} onChangeText={value => { setRent(value); reset(); }} style={styles.input} />
        <Text style={styles.hint}>از {formatToman(String(policy.minRentRial))} تا {formatToman(String(policy.maxRentRial))}</Text>

        <Text style={styles.label}>رتبه اعتباری فرضی (خوداظهاری)</Text>
        <View accessibilityRole="radiogroup" style={styles.gradeGrid}>
          {[0, 5, 10].map(start => <View key={start} style={styles.gradeRow}>
            {grades.slice(start, start + 5).map(option => <Pressable
              key={option} accessibilityRole="radio" accessibilityState={{ checked: option === grade, disabled: busy }}
              accessibilityLabel={toPersianContractText(option)} disabled={busy}
              onPress={() => { setGrade(option); reset(); }}
              style={[styles.grade, option === grade && styles.gradeSelected]}>
              <Text style={[styles.gradeLabel, option === grade && styles.gradeLabelSelected]}>{option}</Text>
            </Pressable>)}
          </View>)}
        </View>
        <Text style={styles.hint}>انتخاب دستی برای برآورد؛ استعلام اعتباری انجام نمی‌شود.</Text>
        <Text style={styles.label}>نرخ سود سالانه بانک (درصد)</Text>
        <TextInput accessibilityLabel="نرخ سود سالانه بانک به درصد" keyboardType="decimal-pad" value={toPersianContractText(rate)}
          editable={!busy} maxLength={10} onChangeText={value => { setRate(value); reset(); }} style={styles.input} />
        <Text style={styles.hint}>۲۳٪ نرخ نمونه است؛ نرخ قطعی و شرایط اصل وام را بانک تعیین می‌کند.</Text>
        <Pressable accessibilityRole="button" disabled={busy} onPress={calculate} style={[styles.button, busy && styles.disabled]}>
          <Text style={styles.buttonText}>{busy ? "در حال محاسبه…" : "محاسبه کامل"}</Text>
        </Pressable>
      </View>}
      {error !== "" && <Text accessibilityRole="alert" style={styles.error}>{error}</Text>}
      {quote && <FinancingResults quote={quote} />}
      {policy && !quote && !busy && <View style={styles.card}>
        <Text style={styles.heading}>برآورد شرایط تأمین مالی</Text>
        <Text style={styles.description}>ابتدا اطلاعات قرارداد را وارد کرده و محاسبه کنید.</Text>
      </View>}
      {!loading && !busy && <Pressable accessibilityRole="button" onPress={() => setReload(n => n + 1)} style={styles.secondary}>
        <Text style={styles.label}>دریافت مجدد تنظیمات</Text>
      </Pressable>}
      <View style={styles.card}>
        <Pressable accessibilityRole="button" accessibilityState={{ expanded: showFormula }} onPress={() => setShowFormula(v => !v)} style={styles.formulaButton}>
          <Text style={styles.label}>مبنای محاسبه و فرمول‌ها {showFormula ? "−" : "+"}</Text>
        </Pressable>
        {showFormula && <Text style={styles.description}>رهن کامل معادل = رهن نقدی + اجاره ماهانه ÷ ضریب تبدیل. تأمین مالی = رهن کامل × نسبت رتبه اعتباری. آورده مستأجر = رهن کامل − تأمین مالی. سود ماهانه = تأمین مالی × نرخ سود سالانه (درصد) ÷ ۱۰۰ ÷ ۱۲. دریافتی مالک = رهن کامل × ضریب تبدیل − کارمزد ۰٫۵٪. مبالغ به ریال کامل و رو به پایین گرد می‌شوند.</Text>}
        <Text style={styles.notice}>این محاسبه رایگان و برآوردی است؛ به معنای اعتبارسنجی، تأیید وام یا پرداخت نیست.</Text>
      </View>
    </ScrollView>
  </SafeAreaView>;
}

const rtl = { textAlign: "right", writingDirection: "rtl" } as const;
const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  brand: { height: 60, alignItems: "flex-end" },
  header: { minHeight: 54, paddingHorizontal: 20, flexDirection: "row", alignItems: "center", justifyContent: "space-between" },
  title: { ...rtl, color: colors.surface, fontFamily: fonts.semibold, fontSize: 17 },
  back: { minHeight: 44, justifyContent: "center", paddingHorizontal: 6 },
  backText: { color: colors.surface, fontFamily: fonts.medium, fontSize: 13 },
  content: { flexGrow: 1, backgroundColor: colors.page, padding: 20, gap: 12 },
  results: { gap: 12 },
  heading: { ...rtl, color: colors.primary, fontFamily: fonts.bold, fontSize: 19 },
  description: { ...rtl, color: colors.text, fontFamily: fonts.regular, fontSize: 13, lineHeight: 22 },
  card: { backgroundColor: colors.surface, borderRadius: radii.lg, borderWidth: 1, borderColor: colors.border, padding: 16, gap: 10 },
  label: { ...rtl, color: colors.primary, fontFamily: fonts.semibold, fontSize: 14, lineHeight: 24 },
  input: { ...rtl, minHeight: 48, paddingHorizontal: 12, borderWidth: 1, borderColor: colors.border, borderRadius: radii.md, color: colors.text, fontFamily: fonts.medium, fontSize: 17 },
  hint: { ...rtl, color: colors.text, fontFamily: fonts.regular, fontSize: 12, lineHeight: 20 },
  policy: { flexDirection: "row-reverse", alignItems: "center", justifyContent: "space-between", padding: 10, backgroundColor: colors.infoSoft, borderRadius: radii.md },
  gradeGrid: { gap: 8 },
  gradeRow: { flexDirection: "row-reverse", gap: 6 },
  grade: { flex: 1, minHeight: 44, alignItems: "center", justifyContent: "center", borderRadius: radii.sm, borderWidth: 1, borderColor: colors.border, backgroundColor: colors.surface },
  gradeSelected: { borderColor: colors.primary, backgroundColor: colors.primary },
  gradeLabel: { color: colors.primary, fontFamily: fonts.semibold, fontSize: 14 },
  gradeLabelSelected: { color: colors.surface },
  button: { minHeight: 48, borderRadius: radii.md, alignItems: "center", justifyContent: "center", backgroundColor: colors.accent },
  buttonText: { color: colors.primary, fontFamily: fonts.bold, fontSize: 14 },
  disabled: { opacity: .6 },
  secondary: { minHeight: 46, borderWidth: 1, borderColor: colors.border, borderRadius: radii.md, alignItems: "center", justifyContent: "center", backgroundColor: colors.surface },
  hero: { backgroundColor: colors.primary, borderRadius: radii.md, padding: 15, gap: 6, alignItems: "flex-end" },
  heroLabel: { ...rtl, color: colors.surface, fontFamily: fonts.medium, fontSize: 13 },
  heroAmount: { ...rtl, color: colors.surface, fontFamily: fonts.bold, fontSize: 23, lineHeight: 38 },
  heroBadge: { backgroundColor: colors.accent, paddingHorizontal: 10, paddingVertical: 4, borderRadius: radii.sm },
  heroBadgeText: { color: colors.primary, fontFamily: fonts.bold, fontSize: 13 },
  track: { height: 8, width: "100%", borderRadius: 4, backgroundColor: "#38635D", overflow: "hidden" },
  trackFill: { alignSelf: "flex-end", height: 8, borderRadius: 4, backgroundColor: colors.accent },
  range: { flexDirection: "row-reverse", gap: 8, width: "100%" },
  rangeItem: { flex: 1, paddingTop: 8, borderTopWidth: 1, borderTopColor: "#38635D", gap: 2 },
  rangeLabel: { ...rtl, color: "#D8E7E3", fontFamily: fonts.regular, fontSize: 12 },
  rangeAmount: { ...rtl, color: colors.surface, fontFamily: fonts.medium, fontSize: 13 },
  metric: { padding: 11, gap: 2, borderRadius: radii.sm, backgroundColor: colors.page },
  metricLabel: { ...rtl, color: colors.text, fontFamily: fonts.regular, fontSize: 12, lineHeight: 19 },
  metricAmount: { ...rtl, color: colors.primary, fontFamily: fonts.bold, fontSize: 16, lineHeight: 25 },
  emphasis: { backgroundColor: colors.accentSoft },
  emphasisAmount: { color: colors.primary },
  sectionHeader: { flexDirection: "row-reverse", alignItems: "center", justifyContent: "space-between", flexWrap: "wrap", gap: 4 },
  tag: { color: colors.primary, backgroundColor: colors.infoSoft, fontFamily: fonts.semibold, fontSize: 12, borderRadius: radii.sm, paddingHorizontal: 8, paddingVertical: 4 },
  notice: { ...rtl, color: colors.text, fontFamily: fonts.regular, fontSize: 12, lineHeight: 21, backgroundColor: colors.infoSoft, borderRadius: radii.sm, padding: 9 },
  formulaButton: { minHeight: 44, justifyContent: "center" },
  error: { ...rtl, color: "#991B1B", fontFamily: fonts.medium, fontSize: 13, lineHeight: 22, backgroundColor: "#FEE2E2", padding: 12, borderRadius: radii.md },
});

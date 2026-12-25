import { useEffect, useRef, useState } from "react";
import { useRouter } from "expo-router";
import { Keyboard, Modal, Pressable, ScrollView, StyleSheet, TextInput, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { toPersianContractText } from "@/pdf/contractPdfTypes";
import { SafeAreaView } from "react-native-safe-area-context";
import { BrandLogo } from "@/components/BrandLogo";
import Svg, { Path } from "react-native-svg";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { getRentPolicy, type RentPolicy } from "@/api/rentEstimate";
import {
  buildFinancingInputs, getFinancingQuote, grades, formatToman,
  type Grade, type FinancingEstimate,
} from "@/api/financingEstimate";
import { colors, fonts, radii } from "@/theme";

export function comparisonWidth(a:string,b:string,value:string):number {
  const x=BigInt(a),y=BigInt(b),max=x>y?x:y;return max===0n?0:Number(BigInt(value)*10000n/max)/100;
}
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
      <View style={styles.comparisonTrack}><View style={[styles.comparisonFill,{width:`${comparisonWidth(quote.monthlyRentRial,quote.monthlyInterestRial,quote.monthlyRentRial)}%`,backgroundColor:"#9DBEB3"}]}/></View>
      <Metric label="سود ماهانه بانک" amount={quote.monthlyInterestRial} />
      <View style={styles.comparisonTrack}><View style={[styles.comparisonFill,{width:`${comparisonWidth(quote.monthlyRentRial,quote.monthlyInterestRial,quote.monthlyInterestRial)}%`}]}/></View>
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
  const [gradePicker, setGradePicker] = useState(false);
  const [resultScreen, setResultScreen] = useState(false);
  const activeQuote = useRef<AbortController | null>(null);

  useEffect(() => {
    if (status === "unauthenticated" || status === "config-error") {
      router.replace("/(auth)/login"); return;
    }
    if (status !== "authenticated") return;
    const controller = new AbortController();
    let active = true;
    const timeout = setTimeout(() => controller.abort(), 10000);
    setPolicy(null); setQuote(null); setResultScreen(false); setError(""); setLoading(true); setBusy(false);
    getRentPolicy(apiRequest, controller.signal).then(p => { if (active) setPolicy(p); })
      .catch(() => { if (active) setError("دریافت تنظیمات ماشین‌حساب ممکن نیست."); })
      .finally(() => { clearTimeout(timeout); if (active) setLoading(false); });
    return () => {
      active = false; clearTimeout(timeout); controller.abort();
      activeQuote.current?.abort(); activeQuote.current = null;
    };
  }, [status, apiRequest, router, reload]);

  const reset = () => { setQuote(null); setError(""); setResultScreen(false); };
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
      if (activeQuote.current === controller && !controller.signal.aborted) { setQuote(data); setResultScreen(true); }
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
  if (resultScreen && quote) return <SafeAreaView style={[styles.safe, styles.lightSafe]}>
    <View style={styles.lightHeader}><Pressable accessibilityRole="button" accessibilityLabel="بازگشت" onPress={() => setResultScreen(false)} style={styles.back}><Svg width={22} height={22} viewBox="0 0 24 24"><Path d="M15 5 L8 12 L15 19" fill="none" stroke={colors.primary} strokeWidth={2.2} strokeLinecap="round" strokeLinejoin="round" /></Svg></Pressable><Text style={styles.lightTitle}>نتیجه برآورد</Text></View>
    <ScrollView contentContainerStyle={styles.content} key="results">
      <FinancingResults quote={quote}/>
      <Pressable accessibilityRole="button" onPress={() => setResultScreen(false)} style={styles.button}><Text style={styles.buttonText}>ویرایش اطلاعات</Text></Pressable>
    </ScrollView>
  </SafeAreaView>;
  return <SafeAreaView style={[styles.safe, styles.lightSafe]}>
    <View style={styles.lightHeader}>
      <Pressable accessibilityRole="button" accessibilityLabel="بازگشت" onPress={() => router.replace("/(tenant)/home")} style={styles.back}><Svg width={22} height={22} viewBox="0 0 24 24"><Path d="M15 5 L8 12 L15 19" fill="none" stroke={colors.primary} strokeWidth={2.2} strokeLinecap="round" strokeLinejoin="round" /></Svg></Pressable>
      <Text style={styles.lightTitle}>ماشین‌حساب رهن</Text>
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
        <View style={styles.inputColumns}>
          <View style={styles.inputColumn}><Text style={styles.label}>رهن نقدی (تومان)</Text>
            <TextInput accessibilityLabel="رهن نقدی به تومان" keyboardType="number-pad" value={toPersianContractText(cash)}
              editable={!busy} maxLength={24} onChangeText={value => { setCash(value); reset(); }} style={styles.input} />
          </View>
          <View style={styles.inputColumn}><Text style={styles.label}>اجاره ماهانه (تومان)</Text>
            <TextInput accessibilityLabel="اجاره ماهانه به تومان" keyboardType="number-pad" value={toPersianContractText(rent)}
              editable={!busy} maxLength={24} onChangeText={value => { setRent(value); reset(); }} style={styles.input} />
          </View>
        </View>
        <Text style={styles.label}>رتبه اعتباری فرضی</Text>
        <Pressable accessibilityRole="button" accessibilityLabel="انتخاب رتبه اعتباری فرضی" accessibilityState={{expanded:gradePicker,disabled:busy}} disabled={busy} onPress={()=>setGradePicker(true)} style={styles.gradeSelect}>
          <Text style={styles.gradeLabel}>{grade}</Text><Svg width={20} height={20} viewBox="0 0 24 24"><Path d="M5 9 L12 16 L19 9" fill="none" stroke={colors.primary} strokeWidth={2} strokeLinecap="round" /></Svg>
        </Pressable>
        <Modal visible={gradePicker} transparent animationType="slide" onRequestClose={()=>setGradePicker(false)}>
          <Pressable accessibilityLabel="بستن انتخاب رتبه" style={styles.modalBackdrop} onPress={()=>setGradePicker(false)} />
          <View style={styles.gradeSheet}><View style={styles.handle}/><Text style={styles.heading}>رتبه اعتباری را انتخاب کنید</Text>
            <Text style={styles.hint}>انتخاب فرضی برای محاسبه</Text>
            <ScrollView contentContainerStyle={styles.gradeGrid}>
              {[0,3,6,9,12].map(start=><View key={start} style={styles.gradeRow}>
                {grades.slice(start,start+3).map(option=><Pressable key={option} accessibilityRole="radio" accessibilityState={{checked:grade===option}} onPress={()=>{setGrade(option);reset();setGradePicker(false);}} style={[styles.grade,grade===option&&styles.gradeSelected]}><Text style={[styles.gradeLabel,grade===option&&styles.gradeLabelSelected]}>{option}</Text></Pressable>)}
              </View>)}
            </ScrollView>
            <Pressable accessibilityRole="button" onPress={()=>setGradePicker(false)} style={styles.button}><Text style={styles.buttonText}>بازگشت</Text></Pressable>
          </View>
        </Modal>
        <View style={styles.rateRow}><Text style={styles.label}>نرخ سود سالانه بانک (درصد)</Text>
        <TextInput accessibilityLabel="نرخ سود سالانه بانک به درصد" keyboardType="decimal-pad" value={toPersianContractText(rate)}
          editable={!busy} maxLength={10} onChangeText={value => { setRate(value); reset(); }} style={[styles.input,styles.rateInput]} /></View>
        <Text style={styles.hint}>۲۳٪ نرخ نمونه است؛ نرخ قطعی و شرایط اصل وام را بانک تعیین می‌کند.</Text>
        <Pressable accessibilityRole="button" disabled={busy} onPress={calculate} style={[styles.button, busy && styles.disabled]}>
          <Text style={styles.buttonText}>{busy ? "در حال محاسبه…" : "مشاهده نتیجه"}</Text>
        </Pressable>
      </View>}
      {error !== "" && <Text accessibilityRole="alert" style={styles.error}>{error}</Text>}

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
  lightSafe:{backgroundColor:colors.page},
  lightHeader:{direction:"ltr",minHeight:54,paddingHorizontal:16,flexDirection:"row",alignItems:"center",justifyContent:"space-between"},
  lightTitle:{...rtl,color:colors.primary,fontFamily:fonts.bold,fontSize:21},
  inputColumns:{flexDirection:"row-reverse",direction:"ltr",gap:9},
  inputColumn:{flex:1,gap:5},
  rateRow:{flexDirection:"row-reverse",direction:"ltr",alignItems:"center",justifyContent:"space-between",gap:8},
  rateInput:{width:80,textAlign:"center"},
  gradeSelect:{minHeight:46,flexDirection:"row-reverse",direction:"ltr",alignItems:"center",justifyContent:"space-between",borderColor:colors.border,borderWidth:1,borderRadius:10,paddingHorizontal:13},
  modalBackdrop:{flex:1,backgroundColor:"#0D3B3666"},
  gradeSheet:{backgroundColor:colors.page,borderTopLeftRadius:24,borderTopRightRadius:24,padding:18,gap:12,maxHeight:"80%"},
  handle:{height:4,width:44,backgroundColor:colors.muted,borderRadius:2,alignSelf:"center"},
  comparisonTrack:{height:8,borderRadius:4,overflow:"hidden",backgroundColor:colors.border,alignItems:"flex-end"},
  comparisonFill:{height:8,backgroundColor:"#229A72",borderRadius:4},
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

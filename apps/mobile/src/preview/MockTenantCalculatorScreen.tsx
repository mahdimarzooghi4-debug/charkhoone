import { Link, useRouter } from "expo-router";
import { useState } from "react";
import { Modal, Pressable, SafeAreaView, ScrollView, StyleSheet, TextInput, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { BrandLogo } from "@/components/BrandLogo";
import { FigmaSvg } from "@/components/FigmaSvg";
import { figmaAssets } from "@/figmaAssets";
import { colors, fonts, radii } from "@/theme";
import { clampMockAmount, formatMockNumber, parseMockAmount, MOCK_CASH_DEPOSIT_MAX, MOCK_CASH_DEPOSIT_STEP, MOCK_MONTHLY_RENT_MAX, MOCK_MONTHLY_RENT_STEP, MOCK_CREDIT_GRADE_RATIOS } from "./mockTenantData";
import { useMockPreview } from "./MockPreviewProvider";

/**
 * Figma "Calculator / Manual Estimate" (65:55) for the isolated tenant MOCK.
 * The Figma figure of 18.5m is a stale visual fixture. The default unverified
 * C3 preview now uses the approved 40% ratio; no bank calls occur.
 */
function PreviewAmount({ label, value, maximum, step, limit, onChange }: {
  label: string;
  value: number;
  maximum: number;
  step: number;
  limit: string;
  onChange: (amount: number) => void;
}) {
  const [trackWidth, setTrackWidth] = useState(240);
  const [editing, setEditing] = useState<string | null>(null);
  const progress = maximum > 0 ? value / maximum : 0;
  const percentage = `${progress * 100}%` as `${number}%`;

  const commit = () => {
    if (editing !== null) onChange(clampMockAmount(parseMockAmount(editing), maximum));
    setEditing(null);
  };
  const moveTo = (locationX: number) => {
    if (!Number.isFinite(locationX) || trackWidth <= 0) return;
    const ratio = Math.max(0, Math.min(1, 1 - locationX / trackWidth));
    const next = Math.round(ratio * maximum / step) * step;
    onChange(clampMockAmount(next, maximum));
  };

  return (
    <View style={styles.amountGroup}>
      <Text style={styles.amountLabel}>{label}</Text>
      <View style={styles.amountValueRow}>
        <Text style={styles.currency}>تومان</Text>
        <TextInput
          accessibilityLabel={`${label} به تومان`}
          keyboardType="number-pad"
          selectTextOnFocus
          value={editing === null ? formatMockNumber(value) : editing}
          onFocus={() => setEditing(formatMockNumber(value))}
          onChangeText={input => setEditing(input.replace(/[0-9]/g, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]))}
          onBlur={commit}
          onSubmitEditing={commit}
          style={styles.amountValue}
        />
      </View>
      <View
        accessible
        accessibilityRole="adjustable"
        accessibilityLabel={label}
        accessibilityValue={{ min: 0, max: maximum, now: value }}
        accessibilityActions={[{ name: "increment" }, { name: "decrement" }]}
        onAccessibilityAction={event => onChange(clampMockAmount(value + (event.nativeEvent.actionName === "increment" ? step : -step), maximum))}
        onLayout={event => setTrackWidth(event.nativeEvent.layout.width)}
        onStartShouldSetResponder={() => true}
        onMoveShouldSetResponder={() => true}
        onResponderGrant={event => moveTo(event.nativeEvent.locationX)}
        onResponderMove={event => moveTo(event.nativeEvent.locationX)}
        style={styles.sliderTrack}
      >
        {/* Keep the base, fill and thumb on the same 19px center line. */}
        <View pointerEvents="none" style={styles.sliderBase} />
        <View pointerEvents="none" style={[styles.sliderFill, { width: percentage }]} />
        <View pointerEvents="none" style={[styles.sliderThumb, { right: `${progress * 100}%` as `${number}%` }]} />
      </View>
      <View style={styles.sliderLabels}>
        <Text style={styles.sliderLimit}>{limit}</Text>
        <Text style={styles.sliderLimit}>۰</Text>
      </View>
      <View style={styles.adjustRow}>
        <Pressable accessibilityRole="button" accessibilityLabel={`افزایش ${label}`} onPress={() => onChange(clampMockAmount(value + step, maximum))} style={styles.adjustButton}><Text style={styles.adjustText}>+ افزایش</Text></Pressable>
        <Pressable accessibilityRole="button" accessibilityLabel={`کاهش ${label}`} onPress={() => onChange(clampMockAmount(value - step, maximum))} style={styles.adjustButton}><Text style={styles.adjustText}>− کاهش</Text></Pressable>
      </View>
    </View>
  );
}

export function MockTenantCalculatorScreen() {
  const router = useRouter();
  const [gradeDropdownOpen, setGradeDropdownOpen] = useState(false);
  const { selfReportedGrade, setSelfReportedGrade, cashDeposit, monthlyRent, bankRateInput, setBankRateInput, setCashDeposit, setMonthlyRent, financialModel } = useMockPreview();
  return (
    <SafeAreaView style={styles.safe}>
      <View style={styles.brand}><BrandLogo /></View>
      <View style={styles.appBar}>
        <Pressable accessibilityRole="button" accessibilityLabel="بازگشت به خانه مستأجر" onPress={() => router.replace("/preview/home")} style={styles.back}><View pointerEvents="none" style={styles.backIcon}><FigmaSvg uri={figmaAssets.back} width={24} height={40} /></View></Pressable>
        <Text style={styles.appBarTitle}>محاسبه شرایط</Text>
      </View>
      <ScrollView contentContainerStyle={styles.content} showsVerticalScrollIndicator={false}>
        <Text style={styles.heading}>شرایط قرارداد را وارد کنید</Text>
        <Text style={styles.intro}>با وارد کردن مبلغ رهن و اجاره، محدوده تقریبی قابل تأمین را مشاهده کنید.</Text>
        <View style={styles.card}>
          <PreviewAmount label="مبلغ رهن" value={cashDeposit} maximum={MOCK_CASH_DEPOSIT_MAX} step={MOCK_CASH_DEPOSIT_STEP} limit="۱ میلیارد" onChange={setCashDeposit} />
          <View style={styles.divider} />
          <PreviewAmount label="اجاره ماهانه" value={monthlyRent} maximum={MOCK_MONTHLY_RENT_MAX} step={MOCK_MONTHLY_RENT_STEP} limit="۵۰ میلیون" onChange={setMonthlyRent} />
        </View>
        <View style={styles.card}>
          <Text style={styles.amountLabel}>رتبه اعتباری خوداظهاری (تأییدنشده)</Text>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={"رتبه اعتباری انتخاب‌شده " + selfReportedGrade + "، بازکردن فهرست کشویی"}
            accessibilityState={{ expanded: gradeDropdownOpen }}
            onPress={() => setGradeDropdownOpen(true)}
            style={styles.gradeDropdown}
          >
            <Text style={styles.gradeArrow}>⌄</Text>
            <Text style={styles.gradeDropdownValue}>{selfReportedGrade} — {MOCK_CREDIT_GRADE_RATIOS[selfReportedGrade]}٪</Text>
          </Pressable>
          <Modal visible={gradeDropdownOpen} transparent animationType="fade" onRequestClose={() => setGradeDropdownOpen(false)}>
            <View style={styles.gradeOverlay}>
              <Pressable accessibilityRole="button" accessibilityLabel="بستن فهرست رتبه اعتباری" style={StyleSheet.absoluteFill} onPress={() => setGradeDropdownOpen(false)} />
              <View style={styles.gradeSheet}>
                <Text style={styles.gradeSheetTitle}>انتخاب رتبه اعتباری خوداظهاری</Text>
                <Text style={styles.gradeSheetHint}>۱۵ رتبه قابل انتخاب؛ هیچ استعلام رسمی انجام نمی‌شود.</Text>
                <ScrollView style={styles.gradeOptionsScroll} showsVerticalScrollIndicator={true}>
                  {Object.entries(MOCK_CREDIT_GRADE_RATIOS).map(([grade, ratio]) => (
                    <Pressable
                      key={grade}
                      accessibilityRole="radio"
                      accessibilityLabel={"رتبه " + grade + " با سقف " + ratio + " درصد"}
                      accessibilityState={{ selected: selfReportedGrade === grade }}
                      onPress={() => { setSelfReportedGrade(grade); setGradeDropdownOpen(false); }}
                      style={[styles.gradeItem, selfReportedGrade === grade && styles.gradeSelected]}
                    >
                      <Text style={[styles.gradeItemText, selfReportedGrade === grade && styles.gradeSelectedText]}>{selfReportedGrade === grade ? "✓" : ""}</Text>
                      <Text style={styles.gradeItemText}>{grade} — {ratio}٪</Text>
                    </Pressable>
                  ))}
                </ScrollView>
                <Pressable accessibilityRole="button" style={styles.gradeClose} onPress={() => setGradeDropdownOpen(false)}>
                  <Text style={styles.gradeCloseText}>بستن فهرست</Text>
                </Pressable>
              </View>
            </View>
          </Modal>
          <Text style={styles.estimateCaption}>درصد تأمین مالی رتبه انتخابی: {financialModel.financingPercent}٪. این انتخاب فقط برای برآورد رایگان است؛ هیچ استعلام اعتباری انجام نمی‌شود.</Text>
          <Text style={styles.amountLabel}>نرخ سود سالانه اسمی بانک (نمونه: ۲۳٪)</Text>
          <TextInput accessibilityLabel="نرخ سود سالانه اسمی بانک" keyboardType="decimal-pad" value={bankRateInput.replace(/[0-9]/g, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]).replace(".", "٫")} onChangeText={value => {
            const normalized = value.replace(/[۰-۹]/g, digit => String(digit.charCodeAt(0) - 1776)).replace(/[٠-٩]/g, digit => String(digit.charCodeAt(0) - 1632)).replace("٫", ".");
            if (/^\d{0,3}(\.\d{0,2})?$/.test(normalized)) setBankRateInput(normalized);
          }} placeholder="۲۳" style={styles.rateInput} />
          <Text style={styles.estimateCaption}>نرخ واقعی باید از بانک دریافت و تأیید شود. پرداخت ماهانه فقط سود است، نه اصل وام.</Text>
          {bankRateInput.trim() !== "" && Number(bankRateInput) > 100 && <Text style={styles.rateError}>نرخ باید بین صفر تا صد درصد باشد.</Text>}
        </View>
        <View style={styles.estimate}>
          <Text style={styles.estimateTitle}>پرداخت ماهانه تقریبی شما (فقط سود)</Text>
          <Text style={styles.estimateValue}>{financialModel.monthlyInterest}</Text>
          <Text style={styles.estimateCaption}>برآورد خوداظهاری {selfReportedGrade} با نرخ اسمی سالانه {financialModel.annualRate}؛ بازپرداخت اصل، مطابق قرارداد نهایی بانک خواهد بود.</Text>
        </View>
        <View style={styles.estimate}>
          <Text style={styles.estimateTitle}>خالص دریافتی ماهانه مالک (نمونه)</Text>
          <Text style={styles.estimateValue}>{financialModel.ownerNetReceiptExample}</Text>
          <Text style={styles.estimateCaption}>ناخالص {financialModel.ownerGrossReceipt}، معادل ۳٪ رهن کامل قرارداد؛ خالص پس از کارمزد خدمات نمونه ۰٫۵٪. مستقل از سود بانکی مستأجر است و شرایط تسویه باید تأیید شود.</Text>
        </View>
        <View style={styles.info}>
          <Text style={styles.infoTitle}>برآورد اولیه</Text>
          <Text style={styles.infoText}>پس از محاسبه، محدوده قابل تأمین، شرایط مالی و آورده نمونه برای شما نمایش داده می‌شود.</Text>
          <Text style={styles.mockNotice}>MOCK: رهن و اجاره را با لمس یا کشیدن اسلایدر، دکمه‌های کم‌وزیاد یا ورود عدد تغییر دهید. استعلام بانک و پرداخت واقعی انجام نمی‌شود.</Text>
        </View>
        <View style={styles.grow} />
        <Link href="/preview/calculator-result" style={styles.cta}>محاسبه شرایط</Link>
      </ScrollView>
    </SafeAreaView>
  );
}

const rtl = { textAlign: "right" as const, writingDirection: "rtl" as const };
const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  brand: { height: 60, alignItems: "flex-end", paddingHorizontal: 16 },
  appBar: { height: 56, paddingHorizontal: 16, backgroundColor: colors.surface, flexDirection: "row", alignItems: "center", justifyContent: "space-between" },
  back: { width: 40, height: 44, alignItems: "center", justifyContent: "center" },
  backIcon: { width: 24, height: 40, transform: [{ rotate: "180deg" }] },
  appBarTitle: { color: colors.text, fontFamily: fonts.semibold, fontSize: 18, ...rtl },
  content: { flexGrow: 1, paddingHorizontal: 20, paddingTop: 16, paddingBottom: 24, gap: 12 },
  heading: { color: colors.surface, fontFamily: fonts.bold, fontSize: 18, ...rtl },
  intro: { color: colors.page, fontFamily: fonts.regular, fontSize: 13, lineHeight: 20, ...rtl },
  card: { marginTop: 4, borderRadius: radii.lg, borderWidth: 1, borderColor: colors.border, backgroundColor: colors.surface, paddingHorizontal: 24, paddingVertical: 20, gap: 16 },
  amountGroup: { width: "100%", gap: 12, alignItems: "flex-end" },
  amountLabel: { color: colors.muted, fontFamily: fonts.medium, fontSize: 12, ...rtl },
  amountValueRow: { width: "100%", flexDirection: "row", alignItems: "baseline", justifyContent: "flex-end", gap: 8 },
  currency: { color: colors.muted, fontFamily: fonts.medium, fontSize: 12, ...rtl },
  amountValue: { minWidth: 155, color: colors.primary, fontFamily: fonts.bold, fontSize: 25, padding: 0, ...rtl },
  sliderTrack: { position: "relative", height: 38, width: "100%", overflow: "visible" },
  sliderBase: { position: "absolute", top: 17, left: 0, right: 0, height: 4, backgroundColor: colors.border, borderRadius: 2 },
  sliderFill: { position: "absolute", top: 17, right: 0, height: 4, backgroundColor: colors.primary, borderRadius: 2 },
  sliderThumb: { position: "absolute", top: 10, height: 18, width: 18, marginRight: -9, borderRadius: 9, borderWidth: 3, borderColor: colors.primary, backgroundColor: colors.surface },
  sliderLabels: { width: "100%", flexDirection: "row", justifyContent: "space-between" },
  sliderLimit: { color: colors.muted, fontFamily: fonts.regular, fontSize: 10, ...rtl },
  adjustRow: { width: "100%", flexDirection: "row", gap: 8 },
  adjustButton: { flex: 1, minHeight: 42, borderRadius: 8, backgroundColor: colors.page, alignItems: "center", justifyContent: "center" },
  adjustText: { color: colors.primary, fontFamily: fonts.medium, fontSize: 12, textAlign: "center" },
  divider: { height: 1, backgroundColor: colors.border },
  gradeDropdown: { minHeight: 50, borderWidth: 1, borderColor: colors.border, borderRadius: radii.md, paddingHorizontal: 16, flexDirection: "row", alignItems: "center", justifyContent: "space-between", backgroundColor: colors.surface },
  gradeDropdownValue: { color: colors.primary, fontFamily: fonts.semibold, fontSize: 16 },
  gradeArrow: { color: colors.primary, fontFamily: fonts.bold, fontSize: 24 },
  gradeOverlay: { flex: 1, justifyContent: "center", backgroundColor: "rgba(0, 0, 0, 0.4)", padding: 20 },
  gradeSheet: { backgroundColor: colors.surface, maxHeight: "85%", borderRadius: radii.lg, padding: 20, gap: 12 },
  gradeSheetTitle: { color: colors.text, fontFamily: fonts.semibold, fontSize: 17, textAlign: "right" },
  gradeSheetHint: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, textAlign: "right" },
  gradeOptionsScroll: { flexGrow: 0, maxHeight: 460 },
  gradeItem: { minHeight: 45, paddingHorizontal: 16, flexDirection: "row", alignItems: "center", justifyContent: "space-between", borderBottomWidth: 1, borderBottomColor: colors.border },
  gradeSelected: { backgroundColor: colors.infoSoft },
  gradeItemText: { color: colors.primary, fontFamily: fonts.medium, fontSize: 15 },
  gradeSelectedText: { color: colors.primary, fontFamily: fonts.bold },
  gradeClose: { alignSelf: "center", minHeight: 42, justifyContent: "center", paddingHorizontal: 16 },
  gradeCloseText: { color: colors.primary, fontFamily: fonts.medium, fontSize: 14 },
  rateInput: { width: "100%", borderWidth: 1, borderColor: colors.border, borderRadius: 8, minHeight: 44, paddingHorizontal: 12, color: colors.primary, fontFamily: fonts.medium, fontSize: 16, ...rtl },
  rateError: { color: "#B91C1C", fontFamily: fonts.medium, fontSize: 12, ...rtl },
  estimate: { borderRadius: radii.md, borderColor: colors.border, borderWidth: 1, backgroundColor: colors.surface, padding: 14, gap: 6, alignItems: "flex-end" },
  estimateTitle: { width: "100%", color: colors.primary, fontFamily: fonts.semibold, fontSize: 13, ...rtl },
  estimateValue: { width: "100%", color: colors.primary, fontFamily: fonts.bold, fontSize: 20, ...rtl },
  estimateCaption: { width: "100%", color: colors.muted, fontFamily: fonts.regular, fontSize: 11, lineHeight: 18, ...rtl },
  info: { marginTop: 8, gap: 6, alignItems: "flex-end" },
  infoTitle: { width: "100%", color: colors.page, fontFamily: fonts.semibold, fontSize: 14, ...rtl },
  infoText: { width: "100%", color: colors.page, fontFamily: fonts.regular, fontSize: 11, lineHeight: 19, ...rtl },
  mockNotice: { width: "100%", marginTop: 4, color: "#FAD39C", fontFamily: fonts.regular, fontSize: 10, lineHeight: 17, ...rtl },
  grow: { flexGrow: 1, minHeight: 6 },
  cta: { height: 48, lineHeight: 48, borderRadius: radii.md, backgroundColor: colors.page, color: colors.primary, fontFamily: fonts.semibold, fontSize: 15, textAlign: "center", textDecorationLine: "none" },
});

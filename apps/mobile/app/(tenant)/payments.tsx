import { useEffect, useState } from "react";
import { ScrollView, StyleSheet, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { useLocalSearchParams, useRouter } from "expo-router";
import { PrimaryNavigation } from "@/components/PrimaryNavigation";
import { FigmaSvg } from "@/components/FigmaSvg";
import { figmaAssets } from "@/figmaAssets";
import { AppHeader } from "@/components/AppHeader";
import { AppButton } from "@/components/AppButton";
import { activateMobileAccount, formatRial, getMobileFinancialActivity, getMobileContractFundingStatus, getMobileCustomerSettlement, getMobileFinancialLifecycle, getMobileMonthlyProgress } from "@/api/mobileApi";
import { financialStatusLabel, type FinancialActivityPage } from "@/api/financialActivityData";
import { fundingStatusLabel, isContractFundingId, arrearsStatusLabel, contractLifecycleLabel, type ContractFundingStatus } from "@/api/contractFundingData";
import { obligationLabel, type MonthlyProgress } from "@/api/monthlyProgressData";
import { cancellationLabel, type FinancialLifecycle } from "@/api/financialLifecycleData";
import { settlementTransferLabel, type CustomerSettlement } from "@/api/customerSettlementData";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { colors, fonts, radii } from "@/theme";

function formatDue(value: string) {
  return new Intl.DateTimeFormat("fa-IR-u-ca-persian", {
    year: "numeric", month: "short", day: "numeric", timeZone: "Asia/Tehran",
  }).format(new Date(value));
}
function localRial(value: string) {
  return formatRial(value).replace(/[0-9]/g, digit => Number(digit).toLocaleString("fa-IR")).replace(/,/g, "٬").replace(/\./g, "٫");
}

export default function PaymentsScreen() {
  const router = useRouter();
  const { contractId: rawContractId } = useLocalSearchParams<{ contractId?: string }>();
  const contractId = isContractFundingId(rawContractId) ? rawContractId.toLowerCase() : null;
  const invalidContractSelection = rawContractId !== undefined && contractId === null;
  const [funding, setFunding] = useState<ContractFundingStatus | null>(null);
  const [monthly,setMonthly]=useState<MonthlyProgress|null>(null);
  const [monthlyFailed,setMonthlyFailed]=useState(false);
  const [lifecycle,setLifecycle]=useState<FinancialLifecycle|null>(null);
  const [lifecycleFailed,setLifecycleFailed]=useState(false);
  const [settlementFailed,setSettlementFailed]=useState(false);
  const [settlement,setSettlement]=useState<CustomerSettlement|null>(null);
  const [fundingFailed, setFundingFailed] = useState(false);
  const { status, apiRequest } = useMobileAuth();
  const [page, setPage] = useState(1);
  const [retry, setRetry] = useState(0);
  const [data, setData] = useState<{ scope: string; page: FinancialActivityPage } | null>(null);
  const historyScope = `${contractId ?? "all"}:${page}:${retry}`;
  const [failed, setFailed] = useState(false);
  const [accountReady,setAccountReady]=useState(false);
  const [activationFailed,setActivationFailed]=useState(false);

  useEffect(()=>{setPage(1);},[contractId]);

  // Activate the account once per authenticated session/retry, not for each page.
  useEffect(()=>{
    setAccountReady(false);setActivationFailed(false);
    if(status==="unauthenticated"||status==="config-error"){
      router.replace("/(auth)/login");return;
    }
    if(status!=="authenticated")return;
    let active=true;
    activateMobileAccount(apiRequest)
      .then(()=>{if(active)setAccountReady(true);})
      .catch(()=>{if(active)setActivationFailed(true);});
    return ()=>{active=false;};
  },[status,apiRequest,router,retry]);

  // Pagination only reloads role-scoped financial history, never settlement or funding.
  useEffect(()=>{
    setData(null);setFailed(false);
    if(status!=="authenticated"||!accountReady||invalidContractSelection)return;
    let active=true;
    const controller=new AbortController();
    getMobileFinancialActivity(apiRequest,page,controller.signal,contractId??undefined)
      .then(result=>{if(active)setData({scope:historyScope,page:result});})
      .catch(()=>{if(active&&!controller.signal.aborted)setFailed(true);});
    return ()=>{active=false;controller.abort();};
  },[status,accountReady,apiRequest,page,contractId,invalidContractSelection,retry,historyScope]);

  // Fixed contract evidence refreshes only on contract switch or an explicit retry.
  useEffect(()=>{
    setFunding(null);setFundingFailed(false);
    setSettlement(null);setSettlementFailed(false);
    setLifecycle(null);setLifecycleFailed(false);
    setMonthly(null);setMonthlyFailed(false);
    if(status!=="authenticated"||!accountReady||!contractId)return;
    let active=true;
    const controller=new AbortController();
    const onError=(setFailure:(value:boolean)=>void)=>(()=>{
      if(active&&!controller.signal.aborted)setFailure(true);
    });
    void getMobileMonthlyProgress(apiRequest,contractId,controller.signal)
      .then(result=>{if(active)setMonthly(result);}).catch(onError(setMonthlyFailed));
    void getMobileFinancialLifecycle(apiRequest,contractId,controller.signal)
      .then(result=>{if(active)setLifecycle(result);}).catch(onError(setLifecycleFailed));
    void getMobileCustomerSettlement(apiRequest,contractId,controller.signal)
      .then(result=>{if(active)setSettlement(result);}).catch(onError(setSettlementFailed));
    void getMobileContractFundingStatus(apiRequest,contractId,controller.signal)
      .then(result=>{if(active)setFunding(result);}).catch(onError(setFundingFailed));
    return ()=>{active=false;controller.abort();};
  },[status,accountReady,apiRequest,contractId,retry]);
  const currentFunding = status === "authenticated" && funding?.contractId === contractId ? funding : null;
  const evidence = currentFunding?.role === "Tenant" ? currentFunding.contribution : currentFunding?.ownerSettlement;
  const activity = status === "authenticated" && accountReady && data?.scope === historyScope && data.page.page === page ? data.page : null;

  if (invalidContractSelection) return (
    <SafeAreaView style={styles.safe}>
      <AppHeader title="دریافت و پرداخت" />
      <View style={styles.emptyCard}>
        <Text style={styles.errorText}>شناسه قرارداد انتخاب‌شده معتبر نیست؛ سوابق سایر قراردادها نمایش داده نمی‌شود.</Text>
        <AppButton onPress={()=>router.replace("/(tenant)/payments")}>مشاهده همه قراردادهای خودم</AppButton>
      </View>
    </SafeAreaView>
  );
  return (
    <SafeAreaView style={styles.safe}>
      {contractId ? <AppHeader title="دریافت و پرداخت" /> : <View style={styles.titleBar}><Text style={styles.screenTitle}>دریافت و پرداخت</Text></View>}
      <ScrollView contentContainerStyle={styles.scroll} showsVerticalScrollIndicator={false}>
        <View style={styles.noteCard}>
          <Text style={styles.noteTitle}>سوابق مالی قراردادها</Text>
          <Text style={styles.noteText}>{contractId?"سوابق مالی قرارداد انتخاب‌شده":"سوابق مالی همه قراردادهای قابل دسترسی"}</Text>
        </View>
        {activationFailed&&<View style={styles.emptyCard}>
          <Text style={styles.errorText}>فعال‌سازی حساب برای دریافت اطلاعات مالی ناموفق بود.</Text>
          <AppButton onPress={()=>setRetry(value=>value+1)}>بررسی دوباره</AppButton>
        </View>}
        {contractId && status === "authenticated" && accountReady ? <View style={styles.paymentCard}>
          <Text style={styles.emptyTitle}>{currentFunding?.role === "Tenant" ? "وضعیت تأمین آورده مستأجر" : currentFunding?.role === "Owner" ? "تسویه مالک در فسخ قرارداد" : "وضعیت مالی قرارداد"}</Text>
          {currentFunding ? <>
            <Text style={styles.stateText}>وضعیت قرارداد: {contractLifecycleLabel(currentFunding.contractStatus)}</Text>
            {evidence ? <>
              <Text style={styles.amount}>{localRial(evidence.amountRial)}</Text>
              <Text style={styles.emptyTitle}>{fundingStatusLabel(evidence.status)}</Text>
              {evidence.confirmedAtUtc ? <Text style={styles.stateText}>تاریخ تأیید: {formatDue(evidence.confirmedAtUtc)}</Text> : null}
            </> : <Text style={styles.stateText}>سند مالی مربوط به این مرحله هنوز ثبت نشده است.</Text>}
            {currentFunding.role === "Tenant" ? <Text style={styles.stateText}>تأمین اولیه آورده؛ نه مانده فعلی حساب.</Text> : null}
            {currentFunding.arrears ? <View style={styles.emptyCard}>
              <Text style={styles.emptyTitle}>معوقات قرارداد</Text>
              <Text style={styles.stateText}>ماه‌های متوالی معوق: {currentFunding.arrears.consecutiveMissedMonths === null ? "ثبت نشده" : currentFunding.arrears.consecutiveMissedMonths.toLocaleString("fa-IR")} از ۳</Text>
              <Text style={styles.emptyTitle}>{arrearsStatusLabel(currentFunding.arrears.status)}</Text>
              {currentFunding.arrears.status === "Available" && currentFunding.arrears.principalRial !== null &&
                currentFunding.arrears.lostFundReturnRial !== null && currentFunding.arrears.totalRial !== null ? <>
                <Text style={styles.stateText}>اصل معوقه: {localRial(currentFunding.arrears.principalRial)}</Text>
                <Text style={styles.stateText}>بازده ازدست‌رفته صندوق: {localRial(currentFunding.arrears.lostFundReturnRial)}</Text>
                <Text style={styles.amount}>جمع برآورد: {localRial(currentFunding.arrears.totalRial)}</Text>
                {currentFunding.arrears.quoteAtUtc ? <Text style={styles.stateText}>زمان محاسبه: {formatDue(currentFunding.arrears.quoteAtUtc)}؛ مبلغ هنگام تطبیق نهایی ممکن است تغییر کند.</Text> : null}
              </> : null}
            </View> : null}
          </> : fundingFailed ? <><Text style={styles.emptyTitle}>دریافت وضعیت قرارداد ناموفق بود</Text><AppButton onPress={() => setRetry(value => value + 1)}>تلاش دوباره</AppButton></> : <Text style={styles.stateText}>در حال دریافت وضعیت مالی...</Text>}
        </View> : null}
        {contractId && settlement?.contractId===contractId&&<View style={styles.paymentCard}>
          <Text style={styles.emptyTitle}>پایان قرارداد و تسویه عادی</Text>
          <Text style={styles.stateText}>وضعیت قرارداد: {contractLifecycleLabel(settlement.contractStatus)}</Text>
          <Text style={styles.stateText}>بازگشت اصل منابع بانک: {settlementTransferLabel(settlement.bankReturnStatus)}</Text>
          {settlement.role==="Tenant"&&settlement.bankPrincipalRial!==null&&<Text style={styles.stateText}>اصل منابع بانک: {localRial(settlement.bankPrincipalRial)}</Text>}
          {settlement.role==="Tenant"&&settlement.tenantResidualStatus!==null&&<Text style={styles.stateText}>بازگشت مانده مستأجر: {settlementTransferLabel(settlement.tenantResidualStatus)}</Text>}
          {settlement.role==="Tenant"&&settlement.tenantResidualRial!==null&&<Text style={styles.stateText}>مانده مستأجر: {localRial(settlement.tenantResidualRial)}</Text>}
          {settlement.completedAtUtc&&<Text style={styles.stateText}>زمان تکمیل: {formatDue(settlement.completedAtUtc)}</Text>}
          <Text style={styles.stateText}>وضعیت تسویه پس از تأیید نهایی به‌روز می‌شود.</Text>
        </View>}
        {contractId&&settlementFailed&&<View style={styles.emptyCard}>
          <Text style={styles.stateText}>دریافت وضعیت تسویه عادی ناموفق بود.</Text>
          <AppButton onPress={()=>setRetry(value=>value+1)}>بررسی دوباره</AppButton>
        </View>}
        {contractId&&lifecycle?.contractId===contractId&&<View style={styles.paymentCard}>
          <Text style={styles.emptyTitle}>پیشرفت قرارداد</Text>
          <Text style={styles.stateText}>ماه‌های ثبت‌شده: {lifecycle.recordedMonthCount.toLocaleString("fa-IR")} · بسته‌شده: {lifecycle.closedMonthCount.toLocaleString("fa-IR")} · باز: {lifecycle.unclosedMonthCount.toLocaleString("fa-IR")}</Text>
          {lifecycle.lastRecordedDueAtUtc&&<Text style={styles.stateText}>آخرین سررسید ثبت‌شده: {formatDue(lifecycle.lastRecordedDueAtUtc)}</Text>}
          <Text style={styles.stateText}>پرداخت‌های نقش شما در انتظار تطبیق: {lifecycle.ownPaymentsAwaitingReconciliationCount.toLocaleString("fa-IR")}</Text>
          <Text style={styles.stateText}>موارد پوشش مالی حل‌نشده: {lifecycle.unresolvedCoverageCount.toLocaleString("fa-IR")}</Text>
          <Text style={styles.stateText}>بازده ازدست‌رفته محاسبه‌نشده: {lifecycle.openLostFundReturnCount.toLocaleString("fa-IR")}</Text>
          <Text style={styles.stateText}>تسویه فسخ: {cancellationLabel(lifecycle.cancellationSettlementStatus)}</Text>
          {lifecycle.cancellationCompletedAtUtc&&<Text style={styles.stateText}>تکمیل فسخ: {formatDue(lifecycle.cancellationCompletedAtUtc)}</Text>}
          <Text style={styles.stateText}>تسویه پس از تکمیل شرایط قرارداد انجام می‌شود.</Text>
        </View>}
        {contractId&&lifecycleFailed&&<View style={styles.emptyCard}>
          <Text style={styles.stateText}>دریافت پیشرفت قرارداد ناموفق بود.</Text>
          <AppButton onPress={()=>setRetry(value=>value+1)}>بررسی دوباره</AppButton>
        </View>}
        {contractId&&monthly?.contractId===contractId&&<View style={styles.paymentCard}>
          <Text style={styles.emptyTitle}>وضعیت ماه‌به‌ماه تعهدات {monthly.role==="Tenant"?"مستأجر":"مالک"}</Text>
          {monthly.months.length===0&&<Text style={styles.stateText}>تعهد ماهانه ثبت نشده است.</Text>}
          {monthly.months.map(m=><View key={m.month} style={styles.emptyCard}>
            <Text style={styles.emptyTitle}>ماه {m.month.toLocaleString("fa-IR")} — {obligationLabel(m.obligationStatus)}</Text>
            <Text style={styles.stateText}>سررسید: {formatDue(m.dueAtUtc)}</Text>
            {m.closedAtUtc&&<Text style={styles.stateText}>بسته‌شده: {formatDue(m.closedAtUtc)}</Text>}
            {m.payments.length===0&&<Text style={styles.stateText}>پرداختی برای شما ثبت نشده است.</Text>}
            {m.payments.map(p=><View key={p.paymentInstructionId}>
              <Text style={styles.stateText}>{localRial(p.amountRial)} — {p.requiresReconciliation?"در انتظار تطبیق مالی":financialStatusLabel(p.status)}</Text>
              {p.requiresReconciliation&&<Text style={styles.errorText}>نیازمند تطبیق مالی</Text>}
            </View>)}
          </View>)}
          <Text style={styles.stateText}>سوابق تأییدشده در همین صفحه نمایش داده می‌شوند.</Text>
        </View>}
        {contractId&&monthlyFailed&&<View style={styles.emptyCard}>
          <Text style={styles.stateText}>دریافت وضعیت ماهانه ناموفق بود.</Text>
          <AppButton onPress={()=>setRetry(value=>value+1)}>بررسی دوباره</AppButton>
        </View>}
        {!activationFailed&&!activity&&!failed ? <Text style={styles.stateText}>{accountReady?"در حال دریافت سوابق...":"در حال فعال‌سازی دسترسی..."}</Text> : null}
        {failed && status === "authenticated" ? <View style={styles.emptyCard}>
          <Text style={styles.emptyTitle}>دریافت سوابق ناموفق بود</Text>
          <AppButton onPress={() => setRetry(value => value + 1)}>تلاش دوباره</AppButton>
        </View> : null}
        {activity?.items.length === 0 ? <View style={styles.emptyCard}>
          <View style={styles.emptyIcon}><FigmaSvg uri={figmaAssets.creditCard} width={34} height={34} tintColor={colors.primary}/></View>
          <Text style={[styles.emptyTitle,styles.center]}>هنوز سابقه دریافت یا پرداختی ثبت نشده است</Text>
          <Text style={[styles.stateText,styles.center]}>پس از ثبت تعهد مالی، سوابق اینجا نمایش داده می‌شوند.</Text>
        </View> : null}
        {activity?.items.map(payment => (
          <View key={`${payment.paymentInstructionId}:${payment.role}`} style={styles.paymentCard}>
            <Text style={styles.emptyTitle}>{payment.role === "Tenant" ? "پرداخت سود بانک (مستأجر)" : "دریافت مالک"}</Text>
            <View style={styles.row}><Text style={styles.value}>{payment.requiresReconciliation?"نیازمند تطبیق مالی":financialStatusLabel(payment.status)}</Text><Text style={styles.label}>وضعیت</Text></View>
            <View style={styles.row}><Text style={styles.amount}>{localRial(payment.amountRial)}</Text><Text style={styles.label}>مبلغ</Text></View>
            <View style={styles.row}><Text style={styles.value}>ماه {payment.contractMonthNumber.toLocaleString("fa-IR")}</Text><Text style={styles.label}>ماه قرارداد</Text></View>
            <View style={styles.row}><Text style={styles.value}>{formatDue(payment.dueAtUtc)}</Text><Text style={styles.label}>سررسید</Text></View>
            <View style={styles.row}><Text style={styles.value}>{formatDue(payment.updatedAtUtc)}</Text><Text style={styles.label}>آخرین تغییر</Text></View>
          </View>
        ))}
        {(page > 1 || activity?.hasMore) ? <Text style={styles.stateText}>صفحه {page.toLocaleString("fa-IR")}</Text> : null}
        {page > 1 ? <AppButton variant="outline" onPress={() => setPage(value => value - 1)}>صفحه قبل</AppButton> : null}
        {activity?.hasMore && page < 10000 ? <AppButton variant="outline" onPress={() => setPage(value => value + 1)}>صفحه بعد</AppButton> : null}
      </ScrollView>
      <PrimaryNavigation active="payments" returnToTab={!!contractId} />
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  titleBar: { paddingHorizontal: 16, paddingTop: 18 },
  screenTitle: { color: colors.page, fontFamily: fonts.bold, fontSize: 22, textAlign: "right", writingDirection: "rtl" },
  scroll: { paddingHorizontal: 16, paddingTop: 16, paddingBottom: 32, gap: 12 },
  noteCard: { backgroundColor: colors.successSoft, borderRadius: radii.md, padding: 14, gap: 6 },
  noteTitle: { color: colors.primary, fontFamily: fonts.semibold, fontSize: 14, textAlign: "right", writingDirection: "rtl" },
  noteText: { color: colors.primary, fontFamily: fonts.regular, fontSize: 11, lineHeight: 18, textAlign: "right", writingDirection: "rtl" },
  stateText: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, lineHeight: 19, textAlign: "right", writingDirection: "rtl" },
  errorText: { color: "#FCA5A5", fontFamily: fonts.medium, fontSize: 12, lineHeight: 19, textAlign: "right", writingDirection: "rtl" },
  emptyCard: { backgroundColor: colors.surface, borderRadius: radii.md, padding: 18, gap: 8 },
  emptyTitle: { color: colors.text, fontFamily: fonts.semibold, fontSize: 15, textAlign: "right", writingDirection: "rtl" },
  paymentCard: { backgroundColor: colors.surface, borderRadius: radii.md, padding: 16, gap: 9 },
  row: { minHeight: 24, flexDirection: "row", alignItems: "center", justifyContent: "space-between", gap: 12 },
  label: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, textAlign: "right", writingDirection: "rtl" },
  value: { flex: 1, color: colors.text, fontFamily: fonts.medium, fontSize: 12, textAlign: "left" },
  amount: { flex: 1, color: colors.primary, fontFamily: fonts.bold, fontSize: 14, textAlign: "left" },
  emptyIcon:{alignSelf:"center",backgroundColor:colors.successSoft,borderRadius:radii.lg,padding:15},
  center:{textAlign:"center"},
  id: { color: colors.muted, fontFamily: fonts.regular, fontSize: 9, textAlign: "left" },
});

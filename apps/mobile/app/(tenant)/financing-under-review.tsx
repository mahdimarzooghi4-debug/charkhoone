import { useEffect,useState,useRef } from "react";
import { Pressable, ScrollView, StyleSheet, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { BrandedSafeArea } from "@/components/BrandedSafeArea";
import { useRouter } from "expo-router";
import { AppButton } from "@/components/AppButton";
import { applicationStatusLabel, bankApprovalStatusLabel } from "@/api/contractRegistrationData";
import { AppHeader } from "@/components/AppHeader";
import { useMobileBootstrap } from "@/api/useMobileBootstrap";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { getIntakeBankSummary, confirmIntakeBank, formatRial } from "@/api/mobileApi";
import type { IntakeBankSummary } from "@/api/customerIntakeData";
import { colors, fonts, radii } from "@/theme";

function Row({ label, value }: { label: string; value: string }) {
  return (
    <View style={styles.row}>
      <Text selectable style={styles.value}>{value}</Text>
      <Text style={styles.label}>{label}</Text>
    </View>
  );
}

function formatUpdated(value: string) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  return new Intl.DateTimeFormat("fa-IR-u-ca-persian", {
    year: "numeric",
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
  }).format(date);
}

export default function FinancingUnderReviewScreen() {
  const router = useRouter();
  const { status, data, error, loading } = useMobileBootstrap();
  const application = data?.latestCreditApplication ?? null;
  const {apiRequest}=useMobileAuth();
  const [summary,setSummary]=useState<IntakeBankSummary|null>(null);
  const [accepted,setAccepted]=useState(false);
  const [busy,setBusy]=useState(false);
  const [summaryError,setSummaryError]=useState("");
  const [refresh,setRefresh]=useState(0);
  const gate=useRef(false);
  const generation=useRef(0);
  useEffect(()=>{
    const current=++generation.current;setSummary(null);setAccepted(false);setSummaryError("");setBusy(false);gate.current=false;
    if(status!=="authenticated"||application?.status!=="DecisionReady")return;
    const ctrl=new AbortController();
    getIntakeBankSummary(apiRequest,application.creditApplicationId,ctrl.signal).then(result=>{
      if(!ctrl.signal.aborted&&current===generation.current)setSummary(result);
    }).catch(()=>{if(!ctrl.signal.aborted&&current===generation.current)setSummaryError("جمع‌بندی معتبر هنوز در دسترس نیست.");});
    return ()=>{ctrl.abort();generation.current++;};
  },[status,application?.creditApplicationId,application?.status,apiRequest,refresh]);
  async function sendBank(){
    if(!summary?.canSend||!accepted||gate.current||status!=="authenticated")return;
    const current=generation.current;gate.current=true;setBusy(true);setSummaryError("");
    try{await confirmIntakeBank(apiRequest,summary.applicationId,summary.revision);
      if(generation.current===current)router.replace("/(tenant)/home");
    }catch{if(generation.current===current){setAccepted(false);setSummaryError("ارسال تأیید نشد. ابتدا وضعیت پرونده را دوباره بررسی کنید.");}}
    finally{if(generation.current===current){gate.current=false;setBusy(false);}}
  }

  useEffect(() => {
    if (status === "unauthenticated" || status === "config-error") {
      router.replace("/(auth)/login");
    }
  }, [router, status]);

  const allocation = application?.fundingAllocation ?? null;
  const approval = application?.bankApproval ?? null;
  const plan = application?.selectedPlan ?? null;

  return (
    <BrandedSafeArea style={styles.safe}>
      <AppHeader title="وضعیت درخواست" />
      <ScrollView contentContainerStyle={styles.content} showsVerticalScrollIndicator={false}>
        {loading ? <Text style={styles.stateText}>در حال دریافت وضعیت درخواست…</Text> : null}

        {error ? (
          <View style={styles.errorCard}>
            <Text style={styles.errorTitle}>دریافت وضعیت درخواست ناموفق بود</Text>
            <Text style={styles.errorText}>لطفاً دوباره تلاش کنید.</Text>
          </View>
        ) : null}

        {!loading && !error && !application ? (
          <View style={styles.card}>
            <Text style={styles.cardTitle}>درخواست اعتباری ثبت‌شده‌ای وجود ندارد</Text>
            <Text style={styles.body}>
              ابتدا درخواست تأمین مالی خود را ثبت کنید.
            </Text>
          </View>
        ) : null}

        {application ? (
          <>
            <View style={styles.hero}>
              <Text style={styles.heroLabel}>وضعیت درخواست</Text>
              <Text selectable style={styles.heroStatus}>{applicationStatusLabel(application.status)}</Text>
              <Text style={styles.heroNote}>آخرین به‌روزرسانی: {formatUpdated(application.updatedAtUtc)}</Text>
            </View>

            <View style={styles.card}>
              <Text style={styles.cardTitle}>مسیر درخواست</Text>
              {["تأیید خلاصه قرارداد","اعتبارسنجی","جمع‌بندی و تأیید مشتری","ارسال به بانک","پاسخ بانک"].map((item,i)=>{
                const stage=application.status==="Draft"?0:["IdentityPending","OrganizationCheckPending","PlanSelectionPending","PropertyContractPending","ExternalChecksPending","ExternalCheckIndeterminate","NeedsDocuments"].includes(application.status)?1:application.status==="DecisionReady"?2:["BankApprovalPending","FundingPending"].includes(application.status)?4:application.status==="ApprovedFunded"?5:1;
                return <View key={item} style={styles.step}><View style={[styles.stepDot,i===stage&&styles.stepActive]}><Text style={styles.stepNumber}>{i<stage?"✓":i+1}</Text></View><Text style={styles.body}>{item}</Text></View>;
              })}
              {application.status==="PlanSelectionPending"&&<AppButton onPress={()=>router.push("/(tenant)/financing-plans")}>انتخاب طرح بانکی</AppButton>}
            </View>
            {application.status==="DecisionReady"&&<View style={styles.card}>
              <Text style={styles.cardTitle}>جمع‌بندی درخواست</Text>
              {summary?<>
                <View style={styles.resultHero}><Text style={styles.resultLabel}>رتبه اعتباری دریافتی</Text><Text style={styles.resultGrade}>{summary.grade}</Text></View>
                <Row label="طرح انتخابی" value={summary.planTitle}/><Row label="سقف قابل درخواست" value={formatRial(summary.maximumEligibleLoanRial)}/><Row label="رهن کامل معادل" value={formatRial(summary.fullDepositRial)}/><Row label="آورده برآوردی" value={formatRial(summary.estimatedContributionRial)}/><Row label="مدت" value={`${summary.termMonths} ماه`}/><Text style={styles.body}>{summary.interestTerms}</Text>
                <Pressable accessibilityRole="checkbox" accessibilityState={{checked:accepted,disabled:busy||!summary.canSend}} disabled={busy||!summary.canSend} onPress={()=>setAccepted(v=>!v)} style={styles.step}><View style={styles.checkBox}><Text>{accepted?"✓":""}</Text></View><Text style={styles.body}>شرایط را خواندم و ارسال به بانک را تأیید می‌کنم.</Text></Pressable>
                <AppButton disabled={!accepted||!summary.canSend||busy||!!summaryError} onPress={()=>void sendBank()}>ارسال به بانک</AppButton>
                {!summary.canSend&&<Text style={styles.body}>ارسال به بانک هنوز در دسترس نیست.</Text>}
              </>:<Text style={styles.body}>در حال بررسی جمع‌بندی…</Text>}
              {summaryError&&<><Text accessibilityRole="alert" style={styles.body}>{summaryError}</Text><AppButton variant="outline" onPress={()=>setRefresh(v=>v+1)}>بررسی دوباره</AppButton></>}
            </View>}
            <View style={styles.card}>
              <Text style={styles.cardTitle}>درخواست</Text>

              {plan ? (
                <>
                  <Row label="طرح انتخاب‌شده" value={plan.title} />

                  <Row label="نسخه طرح" value={plan.version} />
                  <Row label="مدت" value={`${plan.termMonths.toLocaleString("fa-IR")} ماه`} />
                </>
              ) : (
                <Text style={styles.body}>هنوز طرحی انتخاب نشده است.</Text>
              )}
            </View>

            {approval ? (
              <View style={styles.card}>
                <Text style={styles.cardTitle}>نتیجه بررسی بانک</Text>
                <Row label="وضعیت" value={bankApprovalStatusLabel(approval.status)} />

                <Row label="حداکثر واجد شرایط" value={formatRial(approval.maximumEligibleLoanRial)} />
                {approval.approvedLoanRial ? (
                  <Row label="مبلغ تأییدشده بانک" value={formatRial(approval.approvedLoanRial)} />
                ) : null}
                {approval.reasonCode ? <Text style={styles.body}>برای توضیح علت، با پشتیبانی تماس بگیرید.</Text> : null}
              </View>
            ) : null}

            {allocation ? (
              <View style={styles.card}>
                <Text style={styles.cardTitle}>جزئیات تأمین مالی</Text>
                <Row label="معادل رهن کامل" value={formatRial(allocation.fullDepositEquivalentRial)} />
                <Row label="مبلغ تأییدشده بانک" value={formatRial(allocation.bankApprovedLoanRial)} />
                <Row label="آورده مستأجر" value={formatRial(allocation.tenantContributionRial)} />

              </View>
            ) : null}

            {application.status==="ApprovedFunded"&&<AppButton onPress={()=>router.push("/(tenant)/membership-status")}>تهیه یا استفاده از عضویت چارخونه</AppButton>}
            {(application.status === "ExternalChecksPending" || application.status === "ExternalCheckIndeterminate") &&
              <AppButton onPress={() => router.push("/(tenant)/credit-verification")}>اعتبارسنجی و کد تأیید شرکت</AppButton>}

            <View style={styles.notice}>
              <Text style={styles.noticeText}>
                برای پیگیری، وضعیت درخواست خود را در همین بخش بررسی کنید.
              </Text>
            </View>
          </>
        ) : null}

        <AppButton onPress={() => router.replace("/(tenant)/home")}>بازگشت به خانه</AppButton>
      </ScrollView>
    </BrandedSafeArea>
  );
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.page },
  step:{flexDirection:"row-reverse",direction:"ltr",alignItems:"center",gap:10,paddingVertical:4},
  stepDot:{width:28,height:28,borderRadius:14,backgroundColor:colors.successSoft,alignItems:"center",justifyContent:"center"},
  stepActive:{backgroundColor:colors.accent},
  stepNumber:{fontFamily:fonts.bold,color:colors.primary,fontSize:13},
  checkBox:{width:20,height:20,borderWidth:1,borderColor:colors.primary,borderRadius:4,alignItems:"center",justifyContent:"center"},
  resultHero:{backgroundColor:colors.primary,padding:15,borderRadius:12,gap:5,alignItems:"flex-end"},
  resultLabel:{color:colors.page,fontFamily:fonts.regular,fontSize:12},
  resultGrade:{color:colors.page,fontFamily:fonts.bold,fontSize:28},
  content: { paddingHorizontal: 16, paddingTop: 18, paddingBottom: 36, gap: 14 },
  stateText: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, textAlign: "right", writingDirection: "rtl" },
  errorCard: { backgroundColor: "#FEE2E2", borderRadius: radii.md, padding: 14, gap: 6 },
  errorTitle: { color: "#991B1B", fontFamily: fonts.semibold, fontSize: 13, textAlign: "right", writingDirection: "rtl" },
  errorText: { color: "#991B1B", fontFamily: fonts.regular, fontSize: 11, textAlign: "right" },
  hero: { backgroundColor: colors.surface, borderRadius: radii.lg, padding: 18, gap: 8, alignItems: "flex-end" },
  heroLabel: { color: colors.muted, fontFamily: fonts.regular, fontSize: 11, writingDirection: "rtl" },
  heroStatus: { width: "100%", color: colors.primary, fontFamily: fonts.bold, fontSize: 20, textAlign: "right" },
  heroNote: { color: colors.muted, fontFamily: fonts.regular, fontSize: 11, textAlign: "right", writingDirection: "rtl" },
  card: { backgroundColor: colors.surface, borderWidth: 1, borderColor: colors.border, borderRadius: radii.lg, padding: 16, gap: 11 },
  cardTitle: { color: colors.text, fontFamily: fonts.semibold, fontSize: 14, textAlign: "right", writingDirection: "rtl" },
  row: { flexDirection: "row", alignItems: "center", justifyContent: "space-between", gap: 12 },
  label: { color: colors.muted, fontFamily: fonts.regular, fontSize: 11, textAlign: "right", writingDirection: "rtl" },
  value: { flex: 1, color: colors.text, fontFamily: fonts.medium, fontSize: 11, textAlign: "left" },
  body: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, lineHeight: 20, textAlign: "right", writingDirection: "rtl" },
  notice: { backgroundColor: colors.successSoft, borderRadius: radii.md, padding: 13 },
  noticeText: { color: colors.primary, fontFamily: fonts.regular, fontSize: 11, lineHeight: 18, textAlign: "right", writingDirection: "rtl" },
});

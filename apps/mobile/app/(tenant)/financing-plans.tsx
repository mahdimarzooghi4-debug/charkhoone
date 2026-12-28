import { useCallback, useState } from "react";
import { Pressable, ScrollView, StyleSheet, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { useFocusEffect, useRouter } from "expo-router";
import { AppHeader } from "@/components/AppHeader";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import {
  getMobileFinancingPlans,
  type MobileFinancingPlan,
  activateMobileAccount,
  getMobileBootstrap,
} from "@/api/mobileApi";
import { exactAvailablePlans, getCustomerPublicPlans, planMode, type PlanMode } from "@/api/customerBrowse";
import {parseCatalogPublicOffers,type CatalogPublicOffer} from "../../../web/src/lib/customerPanelData";
import {parseOrganizationPlanOffers,parseCustomerCaseConsent,type CaseChoice,type CustomerCaseView} from "../../../web/src/lib/organizationCaseConsentData";
import { colors, fonts, radii } from "@/theme";

function PlanCard({
  plan,
  onPress,
}: {
  plan: MobileFinancingPlan;
  onPress?: () => void;
}) {
  const content = (
    <>
      <View style={styles.planHeader}>
        <View style={styles.publicBadge}>
          <Text style={styles.publicBadgeText}>طرح عمومی</Text>
        </View>
        <Text style={styles.planTitle}>{plan.title}</Text>
      </View>

      <View style={styles.row}>
        <Text selectable style={styles.value}>{plan.version}</Text>
        <Text style={styles.label}>نسخه طرح</Text>
      </View>
      <View style={styles.row}>
        <Text style={styles.value}>{plan.termMonths.toLocaleString("fa-IR")} ماه</Text>
        <Text style={styles.label}>مدت</Text>
      </View>

      <View style={styles.termsBox}>
        <Text style={styles.termsLabel}>شرایط طرح</Text>
        <Text style={styles.termsText}>{plan.interestTerms}</Text>
      </View>

      {onPress && <Text style={styles.selectText}>بررسی و انتخاب طرح</Text>}
    </>
  );
  return onPress ? <Pressable accessibilityRole="button" onPress={onPress} style={({pressed}) => [styles.planCard, pressed && styles.pressed]}>{content}</Pressable> : <View style={styles.planCard}>{content}</View>;
}

export default function FinancingPlansScreen() {
  const router = useRouter();
  const { status, apiRequest } = useMobileAuth();
  const [plans, setPlans] = useState<MobileFinancingPlan[] | null>(null);
  const [publicOffers,setPublicOffers]=useState<CatalogPublicOffer[]>([]);
  const [orgOffers,setOrgOffers]=useState<CaseChoice[]>([]);
  const [orgCase,setOrgCase]=useState<CustomerCaseView|null>(null);
  const [confirmChoice,setConfirmChoice]=useState<string|null>(null);
  const [submitting,setSubmitting]=useState(false);
  const [message,setMessage]=useState("");
  const [mode, setMode] = useState<PlanMode | null>(null);
  const [plansError, setPlansError] = useState(false);
  const [plansLoading, setPlansLoading] = useState(true);
  const [retry, setRetry] = useState(0);

  // Re-read on focus after returning from a selection or another account.
  // Only PlanSelectionPending grants selection (checked by planMode).
  // No state or route parameter substitutes for the current application's policy.
  useFocusEffect(useCallback(() => {
    setPlans(null);setPublicOffers([]);setOrgOffers([]);setOrgCase(null);setConfirmChoice(null);setMessage(""); setMode(null); setPlansError(false); setPlansLoading(true);
    if (status === "unauthenticated" || status === "config-error") {
      router.replace("/(auth)/login"); return;
    }
    if (status !== "authenticated") return;
    const controller = new AbortController();
    async function load() {
      await activateMobileAccount(apiRequest);
      const bootstrap = await getMobileBootstrap(apiRequest, controller.signal);
      const current = planMode(bootstrap);
      if (!controller.signal.aborted) setMode(current);
      const catalogTask=apiRequest<unknown>("/api/v1/customer/public-plan-offers",{cache:"no-store",signal:controller.signal}).then(parseCatalogPublicOffers).catch(()=>null);
      const plansTask=(async()=>current.kind==="selected"?[current.plan]:current.kind==="select"?exactAvailablePlans(await getMobileFinancingPlans(apiRequest,current.applicationId),current.applicationId):await getCustomerPublicPlans(apiRequest,controller.signal))().catch(()=>null);
      const orgTask=apiRequest<unknown>("/api/v1/customer/organization-plan-offers",{cache:"no-store",signal:controller.signal}).then(parseOrganizationPlanOffers).catch(()=>null);
      const caseTask=current.kind==="select"?apiRequest<unknown>(`/api/v1/credit-applications/${current.applicationId}/organization-plan-consent`,{cache:"no-store",signal:controller.signal}).then(v=>parseCustomerCaseConsent(v,current.applicationId)).catch(()=>null):Promise.resolve(null);
      const [rows,catalog,org,caseView]=await Promise.all([plansTask,catalogTask,orgTask,caseTask]);
      if(!controller.signal.aborted){setPlans(rows);setPlansError(rows===null&&catalog===null);setPublicOffers(catalog??[]);setOrgOffers(org??[]);setOrgCase(caseView);}

    }
    void load().catch(() => { if (!controller.signal.aborted) setPlansError(true); })
      .finally(() => { if (!controller.signal.aborted) setPlansLoading(false); });
    return () => controller.abort();
  }, [apiRequest, status, router, retry]));

  const openConfirmation = (plan: MobileFinancingPlan) => {
    if (mode?.kind !== "select" || plansLoading || plansError) return;
    router.push({
      pathname: "/(tenant)/plan-confirmation",
      params: { applicationId: mode.applicationId, planId: plan.planId, version: plan.version },
    });
  };
  async function capture(choice:CaseChoice){
    if(submitting||mode?.kind!=="select"||orgCase?.applicationId!==mode.applicationId||!orgCase.choices.some(c=>c.acceptanceId===choice.acceptanceId)||confirmChoice!==choice.acceptanceId)return;
    setSubmitting(true);setMessage("");
    try{
      const path=`/api/v1/credit-applications/${mode.applicationId}/organization-plan-consent`;
      await apiRequest(path,{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify({acceptanceId:choice.acceptanceId,organizationId:choice.organizationId,planVersionId:choice.planVersionId,organizationShareBps:choice.organizationShareBps,confirm:true})});
      const result=parseCustomerCaseConsent(await apiRequest(path,{cache:"no-store"}),mode.applicationId);
      if(result?.current?.acceptanceId!==choice.acceptanceId)throw new Error("unverified");
      setOrgCase(result);setConfirmChoice(null);setMessage("درخواست طرح سازمانی ثبت شد.");
    }catch{setMessage("ثبت درخواست تأیید نشد. وضعیت درخواست را دوباره بررسی کنید.");}finally{setSubmitting(false);}
  }
  async function bindOrganization(){
    const current=orgCase?.current;
    if(submitting||mode?.kind!=="select"||orgCase?.applicationId!==mode.applicationId||!current?.canBind||confirmChoice!==current.id)return;
    setSubmitting(true);setMessage("");
    try{
      const path=`/api/v1/credit-applications/${mode.applicationId}/organization-plan-consent`;
      await apiRequest(path+"/"+current.id+"/bind",{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify({confirm:true})});
      const result=parseCustomerCaseConsent(await apiRequest(path,{cache:"no-store"}),mode.applicationId);
      if(result?.current?.id!==current.id||result.current.caseState!=="PlanBound"&&result.current.caseState!=="ContractLinked")throw new Error("unverified");
      setOrgCase(result);setConfirmChoice(null);setMessage("طرح سازمانی در پرونده ثبت شد.");
    }catch{setMessage("ثبت نهایی طرح تأیید نشد. وضعیت درخواست را دوباره بررسی کنید.");}finally{setSubmitting(false);}
  }
  if (status !== "authenticated") return null;
  const displayOrg=[...(orgCase?.choices??[]),...orgOffers.filter(p=>!orgCase?.choices.some(q=>q.acceptanceId===p.acceptanceId)&&orgCase?.current?.acceptanceId!==p.acceptanceId)];
  const catalog=publicOffers.filter(p=>!plans?.some(q=>q.planId===p.planId&&q.version===p.version));

  return (
    <SafeAreaView style={styles.safe}>
      <AppHeader title="انتخاب طرح تأمین مالی" />
      <ScrollView contentContainerStyle={styles.content} showsVerticalScrollIndicator={false}>
        <View style={styles.notice}>
          <Text style={styles.noticeTitle}>طرح‌های تأمین مالی</Text>
          <Text style={styles.noticeText}>
            {mode?.kind === "selected" ? "طرح انتخاب‌شده شما؛ تأیید بانک در مرحله بعد انجام می‌شود." :
              mode?.kind === "select" ? "طرح موردنظر خود را انتخاب کنید." :
              "طرح‌ها را ببینید؛ پس از ثبت درخواست می‌توانید انتخاب کنید."}
          </Text>
          <Text style={styles.noticeText}>مبلغ وام، آورده و سود ماهانه پس از بررسی معتبر پرونده مشخص می‌شوند.</Text>
        </View>
        {plansLoading ? <Text style={styles.stateText}>در حال دریافت طرح‌ها...</Text> : null}
        {plansError && <View style={styles.card}><Text style={styles.description}>دریافت طرح‌ها ناموفق بود.</Text><Pressable accessibilityRole="button" onPress={()=>setRetry(n=>n+1)}><Text style={styles.selectText}>دوباره تلاش کنید</Text></Pressable></View>}
        {!plansLoading && !plansError && plans?.length === 0 && catalog.length===0 && displayOrg.length===0 && !orgCase?.current && <View style={styles.card}><Text style={styles.title}>هنوز طرحی منتشر نشده است</Text><Text style={styles.description}>طرح‌های بانکی پس از انتشار در این بخش قرار می‌گیرند.</Text></View>}
        {!plansLoading && !plansError && plans?.map(plan => <PlanCard key={JSON.stringify([plan.planId,plan.version])}
          plan={plan} onPress={mode?.kind === "select" ? () => openConfirmation(plan) : undefined} />)}
        {displayOrg.length>0&&<Text style={styles.title}>طرح‌های اختصاصی شما</Text>}
        {displayOrg.map(p=><View key={p.acceptanceId} style={styles.planCard}><Text style={styles.planTitle}>{p.title}</Text><Text style={styles.description}>{p.organizationName} · {p.bankName}</Text><Text style={styles.description}>سهم سازمان: {(p.organizationShareBps/100).toLocaleString("fa-IR")}٪ · سهم شما: {(p.tenantShareBps/100).toLocaleString("fa-IR")}٪</Text><Text style={styles.termsText}>{p.interestTerms}</Text>{orgCase?.choices.some(q=>q.acceptanceId===p.acceptanceId)&&!orgCase.current&&(confirmChoice===p.acceptanceId?<><Text style={styles.description}>شرایط و سهم پرداخت را می‌پذیرم و اجازه می‌دهم سازمان وضعیت این درخواست را مشاهده کند.</Text><Pressable disabled={submitting} onPress={()=>void capture(p)}><Text style={styles.selectText}>تأیید و ثبت درخواست</Text></Pressable><Pressable disabled={submitting} onPress={()=>setConfirmChoice(null)}><Text style={styles.description}>انصراف</Text></Pressable></>:<Pressable disabled={submitting} onPress={()=>setConfirmChoice(p.acceptanceId)}><Text style={styles.selectText}>انتخاب طرح</Text></Pressable>)}</View>)}
        {orgCase?.current&&<View style={styles.planCard}><Text style={styles.planTitle}>درخواست طرح سازمانی ثبت‌شده</Text><Text style={styles.description}>{orgCase.current.title} · {orgCase.current.organizationName}</Text>{orgCase.current.canBind&&(confirmChoice===orgCase.current.id?<><Text style={styles.description}>ثبت نهایی همین طرح در پرونده را تأیید می‌کنم.</Text><Pressable disabled={submitting} onPress={()=>void bindOrganization()}><Text style={styles.selectText}>تأیید نهایی</Text></Pressable><Pressable disabled={submitting} onPress={()=>setConfirmChoice(null)}><Text style={styles.description}>انصراف</Text></Pressable></>:<Pressable disabled={submitting} onPress={()=>setConfirmChoice(orgCase.current!.id)}><Text style={styles.selectText}>ثبت نهایی طرح در پرونده</Text></Pressable>)}</View>}
        {!!message&&<Text style={styles.stateText}>{message}</Text>}
        {catalog.length>0&&<Text style={styles.title}>طرح‌های عمومی بانک‌ها</Text>}
        {catalog.map(p=><View key={JSON.stringify([p.planId,p.version])} style={styles.planCard}><Text style={styles.planTitle}>{p.title}</Text><Text style={styles.description}>{p.bankName} · {p.termMonths.toLocaleString("fa-IR")} ماه</Text><Text style={styles.termsText}>{p.interestTerms}</Text><Text style={styles.description}>قابل مشاهده؛ ثبت درخواست هنوز فعال نیست.</Text></View>)}
        <Pressable
          accessibilityRole="button"
          onPress={() => router.back()}
          style={styles.backButton}
        >
          <Text style={styles.backButtonText}>بازگشت</Text>
        </Pressable>
      </ScrollView>
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  content: { paddingHorizontal: 20, paddingTop: 20, paddingBottom: 36, gap: 14 },
  notice: { backgroundColor: colors.successSoft, borderRadius: radii.md, padding: 14, gap: 6 },
  noticeTitle: { color: colors.primary, fontFamily: fonts.semibold, fontSize: 14, textAlign: "right", writingDirection: "rtl" },
  noticeText: { color: colors.primary, fontFamily: fonts.regular, fontSize: 11, lineHeight: 19, textAlign: "right", writingDirection: "rtl" },
  card: { backgroundColor: colors.surface, borderRadius: radii.lg, padding: 18, gap: 8 },
  title: { color: colors.text, fontFamily: fonts.semibold, fontSize: 16, lineHeight: 25, textAlign: "right", writingDirection: "rtl" },
  description: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, lineHeight: 20, textAlign: "right", writingDirection: "rtl" },
  planCard: { backgroundColor: colors.surface, borderWidth: 1, borderColor: colors.border, borderRadius: radii.lg, padding: 16, gap: 12 },
  planHeader: { gap: 8, alignItems: "flex-end" },
  publicBadge: { backgroundColor: colors.successSoft, borderRadius: radii.sm, paddingHorizontal: 9, paddingVertical: 4 },
  publicBadgeText: { color: colors.primary, fontFamily: fonts.medium, fontSize: 10, writingDirection: "rtl" },
  planTitle: { width: "100%", color: colors.text, fontFamily: fonts.semibold, fontSize: 16, textAlign: "right", writingDirection: "rtl" },
  row: { flexDirection: "row", justifyContent: "space-between", alignItems: "center", gap: 12 },
  label: { color: colors.muted, fontFamily: fonts.regular, fontSize: 11, textAlign: "right", writingDirection: "rtl" },
  value: { flex: 1, color: colors.text, fontFamily: fonts.medium, fontSize: 12, textAlign: "left" },
  termsBox: { backgroundColor: colors.page, borderRadius: radii.sm, padding: 12, gap: 6 },
  termsLabel: { color: colors.primary, fontFamily: fonts.semibold, fontSize: 11, textAlign: "right", writingDirection: "rtl" },
  termsText: { color: colors.text, fontFamily: fonts.regular, fontSize: 12, lineHeight: 19, textAlign: "right", writingDirection: "rtl" },
  selectText: { color: colors.accent, fontFamily: fonts.semibold, fontSize: 13, textAlign: "center", writingDirection: "rtl" },
  stateText: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, lineHeight: 19, textAlign: "right", writingDirection: "rtl" },
  errorText: { color: "#FCA5A5", fontFamily: fonts.medium, fontSize: 12, lineHeight: 19, textAlign: "right", writingDirection: "rtl" },
  backButton: { minHeight: 48, borderRadius: radii.md, borderWidth: 1.5, borderColor: colors.page, alignItems: "center", justifyContent: "center", marginTop: 8 },
  backButtonText: { color: colors.page, fontFamily: fonts.medium, fontSize: 14, writingDirection: "rtl" },
  pressed: { opacity: 0.88 },
});

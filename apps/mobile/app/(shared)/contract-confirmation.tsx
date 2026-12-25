import { useEffect, useRef, useState } from "react";
import { ScrollView, View, StyleSheet } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { useLocalSearchParams, useRouter } from "expo-router";
import { AppHeader } from "@/components/AppHeader";
import { AppButton } from "@/components/AppButton";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { getMobileFinalConfirmation, recordMobileFinalConfirmation, formatRial } from "@/api/mobileApi";
import { confirmationId, type FinalConfirmation } from "@/api/finalConfirmationData";
import { contractLifecycleLabel } from "@/api/contractFundingData";
import { colors, fonts, radii } from "@/theme";

const fa = (n:number) => n.toLocaleString("fa-IR");
const rial = (v:string) => formatRial(v).replace(/[0-9]/g, d=>fa(Number(d))).replace(/,/g,"٬");
const date = (v:string) => new Intl.DateTimeFormat("fa-IR-u-ca-persian",{year:"numeric",month:"short",day:"numeric",timeZone:"Asia/Tehran"}).format(new Date(v));

export default function ContractConfirmationScreen() {
  const router = useRouter();
  const {contractId:rawId}=useLocalSearchParams<{contractId?:string}>();
  const contractId=confirmationId(rawId)?rawId.toLowerCase():null;
  const {status,apiRequest}=useMobileAuth();
  const [data,setData]=useState<FinalConfirmation|null>(null);
  const [accepted,setAccepted]=useState(false);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState("");
  const [retry,setRetry]=useState(0);
  const generation=useRef(0);
  const locked=useRef(false);
  useEffect(()=>{
    const current=++generation.current;
    setData(null);setAccepted(false);setBusy(false);setError("");locked.current=false;
    if(status==="unauthenticated"||status==="config-error"){router.replace("/(auth)/login");return;}
    if(status!=="authenticated")return;
    if(!contractId){setError("شناسه قرارداد معتبر نیست.");return;}
    const controller=new AbortController();
    getMobileFinalConfirmation(apiRequest,contractId,controller.signal)
      .then(value=>{if(generation.current===current)setData(value);})
      .catch(()=>{if(generation.current===current)setError("دریافت شرایط قرارداد ناموفق بود.");});
    return ()=>{controller.abort();generation.current++;};
  },[status,apiRequest,contractId,retry,router]);
  const state=status==="authenticated"&&data?.contractId===contractId?data:null;
  async function submit(){
    if(!state?.canConfirm||!state.revision||!contractId||!accepted||locked.current)return;
    const current=generation.current;
    locked.current=true;setBusy(true);setError("");
    try{
      await recordMobileFinalConfirmation(apiRequest,contractId,state.revision);
      if(generation.current===current)setRetry(v=>v+1);
    }catch{if(generation.current===current){setAccepted(false);setError("ثبت تأیید مشخص نیست. وضعیت قرارداد را دوباره بررسی کنید.");}}
    finally{if(generation.current===current){setBusy(false);locked.current=false;}}
  }
  return <SafeAreaView style={styles.safe}>
    <AppHeader title="تأیید نهایی قرارداد"/>
    <ScrollView contentContainerStyle={styles.content}>
      {state?<View style={styles.card}>
        <Text style={styles.title}>{state.role==="Tenant"?"تأیید مستأجر":"تأیید مالک"}</Text>
        <Text style={styles.body}>وضعیت قرارداد: {contractLifecycleLabel(state.contractStatus)}</Text>
        <Text style={styles.body}>تأیید شما: {state.selfConfirmed?"ثبت شده":"ثبت نشده"}</Text>
        <Text style={styles.body}>تأیید طرف مقابل: {state.otherConfirmed?"ثبت شده":"ثبت نشده"}</Text>
        {state.terms?<View style={styles.block}>
          <Text style={styles.body}>شروع: {fa(state.terms.persianStartYear)}/{fa(state.terms.persianStartMonth)}/{fa(state.terms.persianStartDay)} — {fa(state.terms.termMonths)} ماه</Text>
          <Text style={styles.body}>ودیعه نقدی: {rial(state.terms.cashDepositRial)}</Text>
          <Text style={styles.body}>اجاره ماهانه: {rial(state.terms.monthlyRentRial)}</Text>
          <Text style={styles.body}>معادل رهن کامل: {rial(state.terms.fullDepositEquivalentRial)}</Text>
          {state.terms.bankApprovedLoanRial!==null&&state.terms.tenantContributionRial!==null?<>
            <Text style={styles.body}>وام تأییدشده: {rial(state.terms.bankApprovedLoanRial)}</Text>
            <Text style={styles.body}>آورده مورد نیاز: {rial(state.terms.tenantContributionRial)}</Text>
          </>:null}
          <Text style={styles.title}>{state.role==="Tenant"?"سود بانک طبق قرارداد":"دریافتی مالک طبق قرارداد"}</Text>
          {state.terms.schedule.map(m=><Text key={m.month} style={styles.body}>ماه {fa(m.month)} — {date(m.dueAtUtc)} — {rial(m.amountRial)}</Text>)}
        </View>:<Text style={styles.body}>شرایط معتبر قرارداد هنوز کامل نشده است.</Text>}
        {state.canConfirm?<><AppButton variant="outline" disabled={busy} onPress={()=>setAccepted(v=>!v)}>{accepted?"✓ شرایط را بررسی و تأیید می‌کنم":"شرایط را بررسی و تأیید می‌کنم"}</AppButton>
          <AppButton disabled={!accepted||busy||!!error} onPress={()=>void submit()}>{busy?"در حال ثبت…":"ثبت تأیید نهایی"}</AppButton></>:
          <Text style={styles.body}>{!state.enabled?"ثبت تأیید نهایی هنوز فعال نشده است.":state.selfConfirmed?"تأیید شما ثبت شده؛ فعال‌سازی پس از بررسی سامانه انجام می‌شود.":"قرارداد هنوز آماده تأیید نهایی نیست."}</Text>}
      </View>:!error?<Text style={styles.state}>در حال دریافت شرایط قرارداد…</Text>:null}
      {error?<View style={styles.card}><Text style={styles.body}>{error}</Text><AppButton onPress={()=>setRetry(v=>v+1)}>بررسی دوباره</AppButton></View>:null}
      <AppButton variant="outline" onPress={()=>router.push("/(shared)/contracts")}>بازگشت به قراردادها</AppButton>
    </ScrollView>
  </SafeAreaView>;
}
const styles=StyleSheet.create({
  safe:{flex:1,backgroundColor:colors.primary},content:{padding:16,paddingBottom:32,gap:12},
  card:{backgroundColor:colors.surface,borderRadius:radii.lg,padding:16,gap:12},
  block:{gap:8},title:{color:colors.text,fontFamily:fonts.semibold,fontSize:15,textAlign:"right",writingDirection:"rtl"},
  body:{color:colors.text,fontFamily:fonts.regular,fontSize:12,lineHeight:20,textAlign:"right",writingDirection:"rtl"},
  state:{color:colors.page,fontFamily:fonts.regular,fontSize:12,textAlign:"right",writingDirection:"rtl"}
});

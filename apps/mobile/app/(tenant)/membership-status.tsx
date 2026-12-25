import { useEffect,useState } from "react";
import { useRouter } from "expo-router";
import { Pressable, ScrollView, StyleSheet, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { AppHeader } from "@/components/AppHeader";
import { PrimaryNavigation } from "@/components/PrimaryNavigation";
import { FigmaSvg } from "@/components/FigmaSvg";
import { figmaAssets } from "@/figmaAssets";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { getMobileMembershipPlans,getMobileMembershipPurchases,getMobileBootstrap,useMobileMembership,prepareMobileMembership,type MobileCreditApplicationSummary,type MobileMembershipPage,type MobileMembershipPlan,type MobileMembershipPurchase } from "@/api/mobileApi";
import { canUseMembership, membershipRial } from "@/api/membershipData";
import { formatEstimateRial } from "@/api/rentEstimate";
import { colors,fonts,radii } from "@/theme";

const statuses:Record<MobileMembershipPurchase["status"],string>={Active:"پرداخت تأییدشده؛ عضویت فعال",AwaitingPayment:"در انتظار تأیید پرداخت",Refunded:"وجه برگشت داده شده",RequiresActivation:"نیازمند فعال‌سازی"};
function PlanDetails({item}:{item:{uses:number;capRial:string;feeRial:string}}){
  return <>{[["سقف هر استفاده",formatEstimateRial(item.capRial)],["تعداد استفاده",item.uses.toLocaleString("fa-IR")],["حق عضویت",formatEstimateRial(item.feeRial)]].map(([label,value])=><View key={label} style={styles.detailRow}><Text style={styles.detailValue}>{value}</Text><Text style={styles.detail}>{label}</Text></View>)}</>;
}
function Paginator({page,hasMore,move}:{page:number;hasMore:boolean;move:(n:number)=>void}){
  if(page===1&&!hasMore)return null;
  return <View style={styles.navigation}>{page>1&&<Pressable accessibilityRole="button" onPress={()=>move(page-1)} style={styles.action}><Text style={styles.actionText}>صفحه قبل</Text></Pressable>}<Text style={styles.detail}>صفحه {page.toLocaleString("fa-IR")}</Text>{hasMore&&page<10000&&<Pressable accessibilityRole="button" onPress={()=>move(page+1)} style={styles.action}><Text style={styles.actionText}>صفحه بعد</Text></Pressable>}</View>;
}

export default function MembershipStatus(){
  const router=useRouter();
  const {status,apiRequest}=useMobileAuth();
  const [plans,setPlans]=useState<MobileMembershipPage<MobileMembershipPlan>|null>(null);
  const [purchases,setPurchases]=useState<MobileMembershipPage<MobileMembershipPurchase>|null>(null);
  const [planPage,setPlanPage]=useState(1);
  const [purchasePage,setPurchasePage]=useState(1);
  const [reload,setReload]=useState(0);
  const [loading,setLoading]=useState(true);
  const [error,setError]=useState(false);
  const [application,setApplication]=useState<MobileCreditApplicationSummary|null>(null);
  const [selected,setSelected]=useState<string|null>(null);
  const [purchasePlan,setPurchasePlan]=useState<MobileMembershipPlan|null>(null);
  const [busy,setBusy]=useState(false);
  const [message,setMessage]=useState("");
  useEffect(()=>{
    if(status==="unauthenticated"||status==="config-error"){router.replace("/(auth)/login");return;}
    if(status!=="authenticated")return;
    let active=true;const controller=new AbortController();const timeout=setTimeout(()=>controller.abort(),10000);
    setPlans(null);setPurchases(null);setApplication(null);setSelected(null);setPurchasePlan(null);setLoading(true);setError(false);
    Promise.all([getMobileMembershipPlans(apiRequest,planPage,controller.signal),getMobileMembershipPurchases(apiRequest,purchasePage,controller.signal),getMobileBootstrap(apiRequest,controller.signal)])
      .then(([p,m,b])=>{if(active){setPlans(p);setPurchases(m);setApplication(b.latestCreditApplication);}})
      .catch(()=>{if(active)setError(true);})
      .finally(()=>{clearTimeout(timeout);if(active)setLoading(false);});
    return ()=>{active=false;controller.abort();clearTimeout(timeout);};
  },[status,apiRequest,router,planPage,purchasePage,reload]);
  async function confirmUse(){
    if(!selected||!application||busy)return;
    setBusy(true);setMessage("");
    try{
      // Re-read the selected purchase and applicant-owned funding before mutating.
      const [current, latest]=await Promise.all([getMobileMembershipPurchases(apiRequest,purchasePage),getMobileBootstrap(apiRequest)]);
      const item=current.items.find(p=>p.id===selected), app=latest.latestCreditApplication;
      if(!item||!app||app.creditApplicationId!==application.creditApplicationId||
        !canUseMembership(item,current.usageEnabled,app.status,app.fundingAllocation?.bankApprovedLoanRial)) {
        setMessage("شرایط پرونده یا اعتبار عضویت تغییر کرده است. اطلاعات را دوباره بررسی کنید.");return;
      }
      const result=await useMobileMembership(apiRequest,selected,application.creditApplicationId);
      setMessage(result.outcome==="Existing"?"این عضویت قبلاً برای همین پرونده ثبت شده است.":"استفاده از عضویت برای پرونده ثبت شد.");
    }catch{setMessage("ثبت استفاده تأیید نشد. پیش از تلاش دوباره وضعیت عضویت و پرونده را بررسی کنید.");}
    finally{setSelected(null);setBusy(false);setReload(n=>n+1);}
  }
  async function preparePurchase(){
    if(!purchasePlan||!application||busy||application.status!=="ApprovedFunded")return;
    setBusy(true);setMessage("");
    try{await prepareMobileMembership(apiRequest,application.creditApplicationId,purchasePlan);setMessage("طرح عضویت انتخاب شد. تا تأیید پرداخت، عضویت فعال نمی‌شود.");setPurchasePage(1);}
    catch{setMessage("انتخاب طرح تأیید نشد. شرایط پرونده را بررسی کنید.");}
    finally{setPurchasePlan(null);setBusy(false);setReload(n=>n+1);}
  }
  if(status!=="authenticated")return null;
  return <SafeAreaView style={styles.safe}>
    <AppHeader title="عضویت چارخونه" />
    <ScrollView contentContainerStyle={styles.content}>
      {loading&&<Text style={styles.detail}>در حال دریافت اطلاعات عضویت…</Text>}
      {error&&<Text accessibilityRole="alert" style={styles.detail}>ارتباط با بخش عضویت برقرار نشد.</Text>}
      {message!==""&&<Text accessibilityRole="alert" style={styles.detail}>{message}</Text>}
      {application?.status==="ApprovedFunded"&&application.fundingAllocation&&<View style={styles.approved}><Text style={styles.approvedTitle}>درخواست تأمین مالی تأیید شده</Text><Text style={styles.approvedDetail}>قبل از پرداخت آورده، یک عضویت معتبر انتخاب کنید.</Text></View>}
      {purchases&&<><View style={styles.card}><Text style={styles.heading}>عضویت‌های من</Text>{purchases.items.length===0&&<><View style={styles.emptyRow}><FigmaSvg uri={figmaAssets.creditCard} width={30} height={30} tintColor={colors.primary}/><Text style={[styles.name,{flex:1}]}>هنوز عضویتی ثبت نشده است.</Text></View><Text style={styles.detail}>عضویت پس از تأیید پرداخت فعال می‌شود.</Text></>}</View>
        {purchases.items.map(item=><View key={item.id} style={styles.card}><Text style={styles.name}>{item.name}</Text><Text style={styles.status}>{statuses[item.status]??"وضعیت نامشخص"}</Text><PlanDetails item={item}/>{typeof item.usedCount==="number"&&typeof item.remainingUses==="number"&&<Text style={styles.detail}>دفعات مصرف‌شده: {item.usedCount.toLocaleString("fa-IR")} | باقی‌مانده: {item.remainingUses.toLocaleString("fa-IR")}</Text>}
          {application&&canUseMembership(item,purchases.usageEnabled===true,application.status,application.fundingAllocation?.bankApprovedLoanRial)&&
            (selected===item.id?<View style={styles.card}><Text style={styles.detail}>یک نوبت از عضویت برای آخرین پرونده تأییدشده با مبلغ تسهیلات {formatEstimateRial(membershipRial(application.fundingAllocation?.bankApprovedLoanRial)?.toString()??"")} ثبت شود؟</Text><Pressable disabled={busy} onPress={confirmUse} accessibilityRole="button" style={styles.action}><Text style={styles.actionText}>{busy?"در حال ثبت…":"تأیید استفاده"}</Text></Pressable><Pressable disabled={busy} onPress={()=>setSelected(null)} accessibilityRole="button" style={styles.action}><Text style={styles.actionText}>انصراف</Text></Pressable></View>:<Pressable disabled={busy} onPress={()=>setSelected(item.id)} accessibilityRole="button" style={styles.action}><Text style={styles.actionText}>استفاده برای آخرین پرونده تأییدشده</Text></Pressable>)}
        </View>)}
        <Paginator page={purchasePage} hasMore={purchases.hasMore} move={setPurchasePage}/></>}
      {plans&&<><View style={styles.card}><Text style={styles.heading}>طرح‌های عضویت در دسترس</Text>{plans.items.length===0&&<><Text style={styles.name}>طرح منتشرشده‌ای وجود ندارد.</Text><Text style={styles.detail}>طرح‌های مصوب اینجا نمایش داده می‌شوند.</Text></>}</View>
        {plans.items.map(item=><View key={item.id} style={styles.card}><Text style={styles.name}>{item.name}</Text><PlanDetails item={item}/>
          {application?.status==="ApprovedFunded"&&application.fundingAllocation&&
            (membershipRial(item.capRial)??0n)>=(membershipRial(application.fundingAllocation.bankApprovedLoanRial)??1n)&&
            (purchasePlan?.id===item.id?<><Text style={styles.detail}>این طرح را برای خرید انتخاب می‌کنید؟</Text><Pressable disabled={busy} onPress={()=>void preparePurchase()} style={styles.action}><Text style={styles.actionText}>تأیید انتخاب</Text></Pressable><Pressable onPress={()=>setPurchasePlan(null)} style={styles.action}><Text style={styles.actionText}>انصراف</Text></Pressable></>:<Pressable disabled={busy} onPress={()=>setPurchasePlan(item)} style={styles.primaryAction}><Text style={styles.actionText}>انتخاب طرح عضویت</Text></Pressable>)}
        </View>)}
        <Paginator page={planPage} hasMore={plans.hasMore} move={setPlanPage}/>
        <View style={styles.notice}><Text style={styles.detail}>پرداخت آنلاین عضویت هنوز در دسترس نیست؛ پس از تأیید پرداخت، عضویت قابل استفاده خواهد بود.</Text></View></>}
      {application?.status==="ApprovedFunded"&&application.fundingAllocation&&<Pressable accessibilityRole="button" onPress={()=>router.push({pathname:"/(tenant)/payments",params:{contractId:application.fundingAllocation!.contractId}})} style={[styles.card,styles.refresh]}><Text style={styles.actionText}>مشاهده وضعیت تأمین آورده</Text></Pressable>}
      {!loading&&<Pressable accessibilityRole="button" onPress={()=>setReload(n=>n+1)} style={[styles.card,styles.refresh]}><Text style={styles.actionText}>دریافت مجدد اطلاعات</Text></Pressable>}
    </ScrollView>
    <PrimaryNavigation active="contracts" returnToTab />
  </SafeAreaView>;
}

const rtl={textAlign:"right",writingDirection:"rtl"} as const;
const styles=StyleSheet.create({
 safe:{flex:1,backgroundColor:colors.primary},brand:{height:60,alignItems:"flex-end"},
 header:{minHeight:54,paddingHorizontal:20,flexDirection:"row",alignItems:"center",justifyContent:"space-between"},
 title:{...rtl,color:colors.surface,fontFamily:fonts.semibold,fontSize:17},back:{color:colors.surface,fontFamily:fonts.medium,fontSize:13},
 content:{flexGrow:1,backgroundColor:colors.page,padding:20,gap:12},
 heading:{...rtl,color:colors.primary,fontFamily:fonts.bold,fontSize:18},
 card:{backgroundColor:colors.surface,borderRadius:radii.lg,borderWidth:1,borderColor:colors.border,padding:16,gap:8},
 name:{...rtl,color:colors.primary,fontFamily:fonts.semibold,fontSize:16},
 status:{...rtl,color:colors.primary,backgroundColor:colors.infoSoft,padding:8,borderRadius:radii.sm,fontFamily:fonts.medium,fontSize:13},
 detail:{...rtl,color:colors.text,fontFamily:fonts.regular,fontSize:13,lineHeight:22},
 navigation:{flexDirection:"row",alignItems:"center",justifyContent:"center",gap:12},
 action:{minHeight:44,justifyContent:"center",paddingHorizontal:6},actionText:{color:colors.primary,fontFamily:fonts.semibold,fontSize:13},
 refresh:{alignItems:"center"},
 primaryAction:{minHeight:48,backgroundColor:colors.accent,borderRadius:radii.md,alignItems:"center",justifyContent:"center",paddingHorizontal:12},
 approved:{backgroundColor:colors.primary,padding:16,borderRadius:radii.lg,gap:8},
 approvedTitle:{...rtl,color:colors.surface,fontFamily:fonts.bold,fontSize:17},
 approvedDetail:{...rtl,color:colors.surface,fontFamily:fonts.regular,fontSize:13},
 detailRow:{flexDirection:"row",alignItems:"center",justifyContent:"space-between",gap:12,paddingVertical:5},
 detailValue:{color:colors.primary,fontFamily:fonts.semibold,fontSize:13,textAlign:"left",flexShrink:1},
 emptyRow:{flexDirection:"row",alignItems:"center",gap:12,paddingVertical:10},
 notice:{padding:12,borderRadius:radii.md,backgroundColor:"#FFF5E7"},
});

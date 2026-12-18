import { useEffect,useState } from "react";
import { useRouter } from "expo-router";
import { Pressable,SafeAreaView,ScrollView,StyleSheet,Text,View } from "react-native";
import { BrandLogo } from "@/components/BrandLogo";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { getMobileMembershipPlans,getMobileMembershipPurchases,type MobileMembershipPage,type MobileMembershipPlan,type MobileMembershipPurchase } from "@/api/mobileApi";
import { formatEstimateRial } from "@/api/rentEstimate";
import { colors,fonts,radii } from "@/theme";

const statuses:Record<MobileMembershipPurchase["status"],string>={Active:"پرداخت تأییدشده؛ عضویت فعال",AwaitingPayment:"در انتظار تأیید پرداخت",Refunded:"وجه برگشت داده شده",RequiresActivation:"نیازمند فعال‌سازی"};
function PlanDetails({item}:{item:{uses:number;capRial:string;feeRial:string}}){
  return <><Text style={styles.detail}>تعداد دفعات تعریف‌شده در طرح: {item.uses.toLocaleString("fa-IR")}</Text><Text style={styles.detail}>سقف تعریف‌شده: {formatEstimateRial(item.capRial)}</Text><Text style={styles.detail}>حق عضویت: {formatEstimateRial(item.feeRial)}</Text></>;
}
function Paginator({page,hasMore,move}:{page:number;hasMore:boolean;move:(n:number)=>void}){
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
  useEffect(()=>{
    if(status==="unauthenticated"||status==="config-error"){router.replace("/(auth)/login");return;}
    if(status!=="authenticated")return;
    let active=true;const controller=new AbortController();const timeout=setTimeout(()=>controller.abort(),10000);
    setPlans(null);setPurchases(null);setLoading(true);setError(false);
    Promise.all([getMobileMembershipPlans(apiRequest,planPage,controller.signal),getMobileMembershipPurchases(apiRequest,purchasePage,controller.signal)])
      .then(([p,m])=>{if(active){setPlans(p);setPurchases(m);}})
      .catch(()=>{if(active)setError(true);})
      .finally(()=>{clearTimeout(timeout);if(active)setLoading(false);});
    return ()=>{active=false;controller.abort();clearTimeout(timeout);};
  },[status,apiRequest,router,planPage,purchasePage,reload]);
  if(status!=="authenticated")return null;
  return <SafeAreaView style={styles.safe}>
    <View style={styles.brand}><BrandLogo /></View>
    <View style={styles.header}><Pressable accessibilityRole="button" onPress={()=>router.replace("/(tenant)/home")} style={styles.action}><Text style={styles.back}>بازگشت</Text></Pressable><Text style={styles.title}>عضویت چارخونه</Text></View>
    <ScrollView contentContainerStyle={styles.content}>
      {loading&&<Text style={styles.detail}>در حال دریافت اطلاعات عضویت…</Text>}
      {error&&<Text accessibilityRole="alert" style={styles.detail}>ارتباط با بخش عضویت برقرار نشد.</Text>}
      {purchases&&<><Text style={styles.heading}>عضویت‌های من</Text>{purchases.items.length===0&&<Text style={styles.detail}>هنوز خرید ثبت‌شده‌ای برای حساب شما وجود ندارد.</Text>}
        {purchases.items.map(item=><View key={item.id} style={styles.card}><Text style={styles.name}>{item.name}</Text><Text style={styles.status}>{statuses[item.status]??"وضعیت نامشخص"}</Text><PlanDetails item={item}/></View>)}
        <Paginator page={purchasePage} hasMore={purchases.hasMore} move={setPurchasePage}/></>}
      {plans&&<><Text style={styles.heading}>طرح‌های عضویت در دسترس</Text>{plans.items.length===0&&<Text style={styles.detail}>طرح منتشرشده‌ای وجود ندارد.</Text>}
        {plans.items.map(item=><View key={item.id} style={styles.card}><Text style={styles.name}>{item.name}</Text><PlanDetails item={item}/></View>)}
        <Paginator page={planPage} hasMore={plans.hasMore} move={setPlanPage}/>
        <Text style={styles.detail}>پرداخت و استفاده از طرح در این صفحه انجام نمی‌شود. سقف و تعداد دفعات نمایش‌داده‌شده، شرایط تعریف‌شده طرح هستند نه اعتبار یا دفعات باقی‌مانده تأییدشده.</Text></>}
      {!loading&&<Pressable accessibilityRole="button" onPress={()=>setReload(n=>n+1)} style={[styles.card,styles.refresh]}><Text style={styles.actionText}>دریافت مجدد اطلاعات</Text></Pressable>}
    </ScrollView>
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
});

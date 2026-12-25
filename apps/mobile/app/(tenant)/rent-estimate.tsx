import { useEffect, useRef, useState } from "react";
import { useRouter } from "expo-router";
import { Pressable, ScrollView, StyleSheet, Text, TextInput, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { BrandLogo } from "@/components/BrandLogo";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { allowed,formatEstimateRial,getRentPolicy,getRentQuote,type RentPolicy,type RentQuote } from "@/api/rentEstimate";
import { colors,fonts,radii } from "@/theme";

export default function RentEstimate(){
  const router=useRouter();
  const {status,apiRequest}=useMobileAuth();
  const [policy,setPolicy]=useState<RentPolicy|null>(null);
  const [quote,setQuote]=useState<RentQuote|null>(null);
  const [cash,setCash]=useState("");
  const [rent,setRent]=useState("");
  const [error,setError]=useState("");
  const [loading,setLoading]=useState(true);
  const [busy,setBusy]=useState(false);
  const [reload,setReload]=useState(0);
  const activeQuote=useRef<AbortController|null>(null);
  useEffect(()=>{
    if(status==="unauthenticated"||status==="config-error"){
      router.replace("/(auth)/login");return;
    }
    if(status!=="authenticated")return;
    const controller=new AbortController();
    let active=true;
    const timeout=setTimeout(()=>controller.abort(),10000);
    setPolicy(null);setQuote(null);setError("");setLoading(true);setBusy(false);
    getRentPolicy(apiRequest,controller.signal).then(p=>{if(active)setPolicy(p);})
      .catch(()=>{if(active)setError("دریافت تنظیمات ماشین‌حساب ممکن نیست.");})
      .finally(()=>{clearTimeout(timeout);if(active)setLoading(false);});
    return ()=>{active=false;clearTimeout(timeout);controller.abort();activeQuote.current?.abort();activeQuote.current=null;};
  },[status,apiRequest,router,reload]);

  async function calculate(){
    if(!policy||busy||activeQuote.current)return;
    setQuote(null);setError("");
    if(!allowed(policy,cash,rent)){setError("مبلغ‌ها باید عدد صحیح ریالی و در محدوده مجاز باشند.");return;}
    const controller=new AbortController();
    activeQuote.current=controller;
    const timeout=setTimeout(()=>controller.abort(),10000);
    setBusy(true);
    try{
      const data=await getRentQuote(apiRequest,cash,rent,controller.signal);
      if(activeQuote.current===controller&&!controller.signal.aborted)setQuote(data);
    }catch(reason){
      if(activeQuote.current===controller)setError(reason instanceof Error&&reason.message.includes(":400")
        ?"مبالغ خارج از تنظیمات فعلی‌اند. تنظیمات را دوباره دریافت کنید.":"محاسبه انجام نشد. دوباره تلاش کنید.");
    }finally{
      clearTimeout(timeout);
      if(activeQuote.current===controller){activeQuote.current=null;setBusy(false);}
    }
  }
  if(status!=="authenticated")return null;
  return <SafeAreaView style={styles.safe}>
    <View style={styles.brand}><BrandLogo /></View>
    <View style={styles.header}><Pressable accessibilityRole="button" onPress={()=>router.replace("/(tenant)/home")} style={styles.back}><Text style={styles.backText}>بازگشت</Text></Pressable><Text style={styles.title}>ماشین‌حساب رهن</Text></View>
    <ScrollView contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled">
      <Text style={styles.heading}>برآورد رهن کامل</Text>
      <Text style={styles.description}>محدوده‌ها و ضریب تبدیل از تنظیمات جاری چارخونه دریافت می‌شوند. این برآورد تأیید وام نیست.</Text>
      {loading&&<Text accessibilityRole="text" style={styles.description}>در حال دریافت تنظیمات…</Text>}
      {policy&&<View style={styles.card}>
        <Text style={styles.label}>ضریب تبدیل: {(policy.conversionRatio*100).toLocaleString("fa-IR",{maximumFractionDigits:4})}٪</Text>
        <Text style={styles.label}>رهن نقدی (ریال)</Text>
        <TextInput accessibilityLabel="رهن نقدی به ریال" keyboardType="number-pad" value={cash} editable={!busy} maxLength={24} onChangeText={value=>{setCash(value);setQuote(null);setError("");}} style={styles.input}/>
        <Text style={styles.hint}>از {formatEstimateRial(policy.minDepositRial)} تا {formatEstimateRial(policy.maxDepositRial)}</Text>
        <Text style={styles.label}>اجاره ماهانه (ریال)</Text>
        <TextInput accessibilityLabel="اجاره ماهانه به ریال" keyboardType="number-pad" value={rent} editable={!busy} maxLength={24} onChangeText={value=>{setRent(value);setQuote(null);setError("");}} style={styles.input}/>
        <Text style={styles.hint}>از {formatEstimateRial(policy.minRentRial)} تا {formatEstimateRial(policy.maxRentRial)}</Text>
        <Pressable accessibilityRole="button" disabled={busy} onPress={calculate} style={[styles.button,busy&&styles.disabled]}><Text style={styles.buttonText}>{busy?"در حال محاسبه…":"محاسبه رهن کامل"}</Text></Pressable>
      </View>}
      {error!==""&&<Text accessibilityRole="alert" style={styles.error}>{error}</Text>}
      {quote&&<View style={styles.result}><Text style={styles.label}>رهن کامل معادل</Text><Text style={styles.amount}>{formatEstimateRial(quote.fullDepositRial)}</Text><Text style={styles.hint}>ضریب اعمال‌شده: {(Number(quote.conversionRatio)*100).toLocaleString("fa-IR",{maximumFractionDigits:4})}٪</Text></View>}
      {!loading&&<Pressable accessibilityRole="button" disabled={busy} onPress={()=>setReload(n=>n+1)} style={styles.secondary}><Text style={styles.label}>دریافت مجدد تنظیمات</Text></Pressable>}
    </ScrollView>
  </SafeAreaView>;
}

const rtl={textAlign:"right",writingDirection:"rtl"} as const;
const styles=StyleSheet.create({
 safe:{flex:1,backgroundColor:colors.primary},
 brand:{height:60,alignItems:"flex-end"},
 header:{minHeight:54,paddingHorizontal:20,flexDirection:"row",alignItems:"center",justifyContent:"space-between"},
 title:{...rtl,color:colors.surface,fontFamily:fonts.semibold,fontSize:17},
 back:{minHeight:44,justifyContent:"center",paddingHorizontal:6},
 backText:{color:colors.surface,fontFamily:fonts.medium,fontSize:13},
 content:{flexGrow:1,backgroundColor:colors.page,padding:20,gap:12},
 heading:{...rtl,color:colors.primary,fontFamily:fonts.bold,fontSize:20},
 description:{...rtl,color:colors.text,fontFamily:fonts.regular,fontSize:13,lineHeight:22},
 card:{backgroundColor:colors.surface,borderRadius:radii.lg,borderWidth:1,borderColor:colors.border,padding:16,gap:10},
 label:{...rtl,color:colors.primary,fontFamily:fonts.semibold,fontSize:14,lineHeight:24},
 input:{...rtl,minHeight:48,paddingHorizontal:12,borderWidth:1,borderColor:colors.border,borderRadius:radii.md,color:colors.text,fontFamily:fonts.medium,fontSize:17},
 hint:{...rtl,color:colors.text,fontFamily:fonts.regular,fontSize:12,lineHeight:20},
 button:{minHeight:48,borderRadius:radii.md,alignItems:"center",justifyContent:"center",backgroundColor:colors.primary},
 buttonText:{color:colors.surface,fontFamily:fonts.semibold,fontSize:14},
 disabled:{opacity:.6},
 secondary:{minHeight:46,borderWidth:1,borderColor:colors.border,borderRadius:radii.md,alignItems:"center",justifyContent:"center",backgroundColor:colors.surface},
 result:{backgroundColor:colors.infoSoft,borderRadius:radii.lg,padding:16,gap:8},
 amount:{...rtl,color:colors.primary,fontFamily:fonts.bold,fontSize:22,lineHeight:36},
 error:{...rtl,color:"#991B1B",fontFamily:fonts.medium,fontSize:13,lineHeight:22,backgroundColor:"#FEE2E2",padding:12,borderRadius:radii.md},
});

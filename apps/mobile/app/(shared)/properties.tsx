import { useCallback, useState } from "react";
import { ScrollView, View, StyleSheet } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { useFocusEffect, useRouter } from "expo-router";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { activateMobileAccount } from "@/api/mobileApi";
import { getCustomerProperties } from "@/api/customerBrowse";
import { contractLifecycleLabel } from "@/api/contractFundingData";
import { AppHeader } from "@/components/AppHeader";
import { AppButton } from "@/components/AppButton";
import { colors, fonts, radii } from "@/theme";

export default function CustomerPropertiesScreen() {
  const router = useRouter();
  const { status, apiRequest } = useMobileAuth();
  const [page, setPage] = useState(1);
  const [data, setData] = useState<Awaited<ReturnType<typeof getCustomerProperties>> | null>(null);
  const [error, setError] = useState(false);
  const [retry, setRetry] = useState(0);
  useFocusEffect(useCallback(() => {
    setData(null); setError(false);
    if (status === "unauthenticated" || status === "config-error") { router.replace("/(auth)/login"); return; }
    if (status !== "authenticated") return;
    const controller = new AbortController();
    void activateMobileAccount(apiRequest)
      .then(() => controller.signal.aborted ? null : getCustomerProperties(apiRequest, page, controller.signal))
      .then(result => { if (!controller.signal.aborted && result) setData(result); })
      .catch(() => { if (!controller.signal.aborted) setError(true); });
    return () => controller.abort();
  }, [apiRequest, status, router, page, retry]));
  if (status !== "authenticated") return null;
  const current = data?.page === page ? data : null;
  return <SafeAreaView style={styles.safe}><AppHeader title="املاک من" />
    <ScrollView contentContainerStyle={styles.content}>
      <View style={styles.card}><Text style={styles.body}>املاک مرتبط با قراردادهای همین حساب؛ این فهرست استعلام مستقل مالکیت نیست. نقش و وضعیت از آخرین قرارداد قابل دسترس خوانده می‌شود.</Text></View>
      {error ? <View style={styles.card}><Text style={styles.body}>اطلاعات املاک در دسترس نیست.</Text><AppButton onPress={()=>setRetry(n=>n+1)}>بررسی دوباره</AppButton></View> :
        !current ? <Text style={styles.state}>در حال دریافت املاک…</Text> : <>
        <View style={styles.card}><Text style={styles.title}>ملک مرتبط در این صفحه: {current.items.length}</Text><Text style={styles.body}>به‌عنوان مالک: {current.items.filter(c=>c.role==="Owner").length} · به‌عنوان مستأجر: {current.items.filter(c=>c.role==="Tenant").length}</Text></View>
        {current.items.length===0 ? <View style={styles.card}><Text style={styles.body}>در این صفحه ملک مرتبطی ثبت نشده است.</Text><AppButton onPress={()=>router.push("/(shared)/contract-tracking")}>ثبت و پیگیری قرارداد</AppButton></View> :
        current.items.map(item=><View key={item.propertyId} style={styles.card}>
          <Text style={styles.title}>ملک {item.propertyId.slice(0,8)}</Text>
          <Text style={styles.body}>{item.role==="Owner"?"مالک":"مستأجر"} · {contractLifecycleLabel(item.status)}</Text>
          <Text style={styles.body}>آخرین تغییر قرارداد: {new Intl.DateTimeFormat("fa-IR-u-ca-persian", {dateStyle:"long",timeZone:"Asia/Tehran"}).format(new Date(item.updatedAtUtc))}</Text>
          <Text style={styles.body}>نشانی و کدپستی در دسترس نیست.</Text>
          <AppButton variant="outline" onPress={()=>router.push({pathname:"/(tenant)/payments",params:{contractId:item.contractId}})}>وضعیت مالی قرارداد</AppButton>
        </View>)}
        <View style={styles.card}><Text style={styles.title}>صفحه {page}</Text>{page>1&&<AppButton variant="outline" onPress={()=>setPage(n=>n-1)}>صفحه قبل</AppButton>}
          {current.hasMore&&page<10000&&<AppButton variant="outline" onPress={()=>setPage(n=>n+1)}>صفحه بعد</AppButton>}</View>
      </>}
      <AppButton variant="outline" onPress={()=>router.replace("/(tenant)/home")}>بازگشت به خانه</AppButton>
    </ScrollView>
  </SafeAreaView>;
}
const styles=StyleSheet.create({
  safe:{flex:1,backgroundColor:colors.primary},
  content:{padding:16,paddingBottom:32,gap:12},
  card:{padding:16,borderRadius:radii.lg,backgroundColor:colors.surface,gap:12},
  title:{color:colors.primary,fontFamily:fonts.bold,fontSize:15,textAlign:"right",writingDirection:"rtl"},
  body:{color:colors.text,fontFamily:fonts.regular,fontSize:13,lineHeight:22,textAlign:"right",writingDirection:"rtl"},
  state:{color:colors.page,fontFamily:fonts.regular,fontSize:13,textAlign:"right",writingDirection:"rtl"},
});

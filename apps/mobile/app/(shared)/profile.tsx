import { useEffect, useRef, useState } from "react";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { activateMobileAccount, getCustomerNationalId, saveCustomerNationalId } from "@/api/mobileApi";
import { normalizeNationalId, type CustomerNationalIdProfile } from "@/api/nationalIdData";
import { Pressable, ScrollView, StyleSheet, TextInput, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { useRouter } from "expo-router";
import { PrimaryNavigation } from "@/components/PrimaryNavigation";
import { EditableMobileAccount } from "@/components/EditableMobileAccount";
import { colors, fonts, radii } from "@/theme";

export default function ProfileScreen() {
  const router = useRouter();
  const { status, apiRequest } = useMobileAuth();
  const [nationalProfile,setNationalProfile]=useState<CustomerNationalIdProfile|null>(null);
  const [nationalInput,setNationalInput]=useState("");
  const [nationalMessage,setNationalMessage]=useState("");
  const [nationalSaving,setNationalSaving]=useState(false);
  const [nationalUnavailable,setNationalUnavailable]=useState(false);
  const profileGeneration=useRef(0);
  const savingRef=useRef(false);

  useEffect(() => {
    if (status === "unauthenticated" || status === "config-error") {
      router.replace("/(auth)/login");
    }
  }, [router, status]);

  useEffect(()=>{
    const generation=++profileGeneration.current;
    setNationalProfile(null);setNationalInput("");setNationalMessage("");setNationalUnavailable(false);setNationalSaving(false);savingRef.current=false;
    if(status!=="authenticated")return;
    activateMobileAccount(apiRequest).then(()=>getCustomerNationalId(apiRequest)).then(result=>{
      if(profileGeneration.current===generation)setNationalProfile(result);
    }).catch(()=>{if(profileGeneration.current===generation)setNationalUnavailable(true);});
    return ()=>{profileGeneration.current++;};
  },[status,apiRequest]);

  const saveNationalId=async()=>{
    if(status!=="authenticated"||savingRef.current||!nationalProfile?.canSave)return;
    const normalized=normalizeNationalId(nationalInput);
    if(!normalized){setNationalMessage("کد ملی باید ده رقم معتبر باشد.");return;}
    const generation=profileGeneration.current;
    savingRef.current=true;setNationalSaving(true);setNationalMessage("");
    try {
      const saved=await saveCustomerNationalId(apiRequest,normalized);
      if(generation===profileGeneration.current){setNationalProfile(saved);setNationalInput("");setNationalMessage("کد ملی ذخیره شد.");}
    } catch { if(generation===profileGeneration.current)setNationalMessage("ذخیره کد ملی انجام نشد. دوباره تلاش کنید."); }
    finally{if(generation===profileGeneration.current){savingRef.current=false;setNationalSaving(false);}}
  };

  return (
    <SafeAreaView style={styles.safe}>
      <ScrollView contentContainerStyle={styles.scroll} showsVerticalScrollIndicator={false}>
        <Text style={styles.screenTitle}>حساب من</Text>
        <EditableMobileAccount />

        <View style={styles.card}>
          <Text style={styles.cardTitle}>کد ملی</Text>
          {nationalProfile?.saved?<Text style={styles.value}>کد ملی ثبت‌شده: {nationalProfile.nationalIdMasked}</Text>:null}
          <TextInput accessibilityLabel="کد ملی" autoComplete="off" autoCorrect={false} autoCapitalize="none"
            keyboardType="number-pad" maxLength={10} secureTextEntry value={nationalInput} onChangeText={setNationalInput}
            placeholder="کد ملی ده رقمی" editable={status==="authenticated"&&!nationalSaving} style={styles.nationalInput}/>
          <Pressable accessibilityRole="button" disabled={nationalSaving||!nationalProfile?.canSave||!nationalInput}
            accessibilityState={{disabled:nationalSaving||!nationalProfile?.canSave||!nationalInput}}
            onPress={saveNationalId} style={[styles.nationalSave,(nationalSaving||!nationalProfile?.canSave||!nationalInput)&&styles.disabled]}>
            <Text style={styles.nationalSaveText}>{nationalSaving?"در حال ذخیره...":"ذخیره کد ملی"}</Text>
          </Pressable>
          {nationalMessage?<Text accessibilityRole="alert" style={styles.note}>{nationalMessage}</Text>:null}
          {nationalUnavailable||nationalProfile?.canSave===false?<Text style={styles.error}>امکان ثبت کد ملی در حال حاضر فراهم نیست.</Text>:null}
          <Text style={styles.value}>
            {nationalUnavailable ? "وضعیت در دسترس نیست" : nationalProfile?.saved
              ? nationalProfile.verified ? "تطبیق مالکیت تأیید شده" : "تطبیق مالکیت هنوز تأیید نشده"
              : nationalProfile ? "هنوز کد ملی ثبت نشده" : "در حال بررسی وضعیت..."}
          </Text>
          <Text style={styles.note}>ثبت کد ملی به معنای تأیید هویت نیست.</Text>
        </View>

        <View style={styles.card}>
          <Pressable accessibilityRole="button" onPress={() => router.push("/legal/terms")} style={styles.legalRow}><Text style={styles.legalLabel}>قوانین استفاده</Text></Pressable>
          <Pressable accessibilityRole="button" onPress={() => router.push("/legal/privacy")} style={styles.legalRow}><Text style={styles.legalLabel}>حریم خصوصی</Text></Pressable>
        </View>
        <Pressable style={styles.signOut} onPress={() => router.push("/(shared)/sign-out")}>
          <Text style={styles.signOutText}>خروج از حساب</Text>
        </Pressable>
      </ScrollView>

      <PrimaryNavigation active="profile" />
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  scroll: { paddingHorizontal: 16, paddingTop: 18, paddingBottom: 32, gap: 24 },
  screenTitle: { color: colors.page, fontFamily: fonts.bold, fontSize: 22, textAlign: "right", writingDirection: "rtl" },
  card: { backgroundColor: colors.surface, borderWidth: 1, borderColor: colors.border, borderRadius: radii.lg, padding: 16, gap: 12 },
  cardTitle: { color: colors.text, fontFamily: fonts.semibold, fontSize: 15, textAlign: "right", writingDirection: "rtl" },
  row: { minHeight: 30, flexDirection: "row", alignItems: "center", justifyContent: "space-between", gap: 12 },
  label: { color: "#58645F", fontFamily: fonts.regular, fontSize: 12, textAlign: "right", writingDirection: "rtl" },
  value: { color: colors.text, fontFamily: fonts.medium, fontSize: 12 },
  note: { color: "#58645F", fontFamily: fonts.regular, fontSize: 10, lineHeight: 17, textAlign: "right", writingDirection: "rtl" },
  error: { color: "#B91C1C", fontFamily: fonts.medium, fontSize: 11, lineHeight: 18, textAlign: "right", writingDirection: "rtl" },
  nationalInput: { width:"100%",minHeight:44,paddingHorizontal:12,borderWidth:1,borderColor:colors.border,borderRadius:8,fontFamily:fonts.regular,textAlign:"right",writingDirection:"rtl" },
  nationalSave: { padding:11,backgroundColor:colors.primary,borderRadius:10,alignItems:"center" },
  nationalSaveText: { color:colors.page,fontFamily:fonts.semibold,writingDirection:"rtl" },
  disabled: {opacity:0.5},
  signOut: { alignItems: "center", paddingVertical: 14 },
  signOutText: { color: "#FF383C", fontFamily: fonts.semibold, fontSize: 14, writingDirection: "rtl" },
  legalRow: { minHeight: 44, justifyContent: "center" },
  legalLabel: { color: colors.primary, fontFamily: fonts.semibold, textAlign: "right", writingDirection: "rtl", fontSize: 14 },
});

import { useState } from "react";
import { Pressable, StyleSheet, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { useRouter } from "expo-router";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { colors, fonts, radii } from "@/theme";

export default function SignOutScreen() {
  const router = useRouter();
  const { signOut } = useMobileAuth();
  const [working, setWorking] = useState(false);
  const [failed, setFailed] = useState(false);

  const confirm = async () => {
    setWorking(true);
    setFailed(false);
    try {
      await signOut();
      // The root Stack.Protected removes every account screen as soon as the
      // provider has securely cleared the local session. Do not replace only
      // this screen or navigate again after asynchronous server revocation.
    } catch { setFailed(true); } finally {
      setWorking(false);
    }
  };

  return (
    <SafeAreaView style={styles.overlay}>
      <View style={styles.modal}>
        <Text style={styles.title}>خروج از حساب</Text>
        <Text style={styles.description}>
          با خروج از حساب، نشست این دستگاه لغو می‌شود. برای ورود دوباره باید کد تأیید دریافت کنید.
        </Text>
        {failed && <Text accessibilityRole="alert" style={styles.description}>خروج کامل نشد. دوباره تلاش کنید.</Text>}
        <View style={styles.actions}>
          <Pressable style={styles.cancel} onPress={() => router.back()} disabled={working}>
            <Text style={styles.cancelText}>انصراف</Text>
          </Pressable>
          <Pressable style={styles.signOut} onPress={confirm} disabled={working}>
            <Text style={styles.signOutText}>{working ? "در حال خروج..." : "خروج از حساب"}</Text>
          </Pressable>
        </View>
      </View>
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  overlay: { flex: 1, backgroundColor: "rgba(0,0,0,0.5)", alignItems: "center", justifyContent: "center", paddingHorizontal: 24 },
  modal: { width: "100%", backgroundColor: colors.surface, borderRadius: 24, padding: 24, gap: 20 },
  title: { color: colors.text, fontFamily: fonts.semibold, fontSize: 18, textAlign: "right", writingDirection: "rtl" },
  description: { color: colors.muted, fontFamily: fonts.regular, fontSize: 13, lineHeight: 21, textAlign: "right", writingDirection: "rtl" },
  actions: { flexDirection: "row", gap: 12 },
  cancel: { flex: 1, height: 48, borderRadius: radii.md, borderWidth: 1, borderColor: colors.border, backgroundColor: "#F2F2F2", alignItems: "center", justifyContent: "center" },
  cancelText: { color: colors.text, fontFamily: fonts.medium, fontSize: 14, writingDirection: "rtl" },
  signOut: { flex: 1, height: 48, borderRadius: radii.md, backgroundColor: "#D93333", alignItems: "center", justifyContent: "center" },
  signOutText: { color: colors.surface, fontFamily: fonts.medium, fontSize: 14, writingDirection: "rtl" },
});

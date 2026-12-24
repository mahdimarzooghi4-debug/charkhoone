import { useEffect, useState } from "react";
import { StyleSheet, Text, View } from "react-native";
import { useRouter } from "expo-router";
import { AppButton } from "@/components/AppButton";
import { AuthScaffold } from "@/components/AuthScaffold";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { colors, fonts } from "@/theme";

export default function LoginScreen() {
  const router = useRouter();
  const { status, error, signIn } = useMobileAuth();
  const [submitting, setSubmitting] = useState(false);

  useEffect(() => {
    if (status === "authenticated") router.replace("/(tenant)/home");
  }, [router, status]);

  const beginSignIn = async () => {
    setSubmitting(true);
    try { await signIn(); } finally { setSubmitting(false); }
  };

  return <AuthScaffold>
    <View style={styles.titleGroup}>
      <Text style={styles.title}>به چارخونه خوش آمدید</Text>
      <Text style={styles.description}>همراه مالک، حامی مستأجر</Text>
      <Text style={styles.description}>برای ورود یا ثبت‌نام، شماره موبایل خود را در صفحه امن چارخونه وارد کنید و کد پیامک‌شده را تأیید کنید.</Text>
    </View>
    {error ? <Text accessibilityRole="alert" style={styles.error}>ورود در حال حاضر در دسترس نیست. لطفاً دوباره تلاش کنید.</Text> : null}
    <View style={styles.gap32} />
    <AppButton disabled={submitting || status === "loading" || status === "config-error"} onPress={beginSignIn}>
      {submitting || status === "loading" ? "در حال آماده‌سازی..." : "ورود با شماره موبایل"}
    </AppButton>
  </AuthScaffold>;
}

const styles = StyleSheet.create({
  titleGroup: { width: "100%", gap: 12, alignItems: "flex-end" },
  title: { width: "100%", color: colors.page, fontFamily: fonts.semibold, fontSize: 20, lineHeight: 28, textAlign: "right", writingDirection: "rtl" },
  description: { width: "100%", color: colors.border, fontFamily: fonts.regular, fontSize: 14, lineHeight: 24, textAlign: "right", writingDirection: "rtl" },
  error: { width: "100%", marginTop: 16, color: "#FCA5A5", fontFamily: fonts.medium, fontSize: 12, lineHeight: 20, textAlign: "right", writingDirection: "rtl" },
  gap32: { height: 32 },
});

import { useEffect, useState } from "react";
import { StyleSheet, Text, View } from "react-native";
import { useRouter } from "expo-router";
import { AppButton } from "@/components/AppButton";
import { NativeOtpForm } from "@/components/NativeOtpForm";
import { AuthScaffold } from "@/components/AuthScaffold";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { colors, fonts } from "@/theme";

export default function LoginScreen() {
  const router = useRouter();
  const { status, error, signIn, nativeOtpEnabled } = useMobileAuth();
  const [submitting, setSubmitting] = useState(false);
  const [nativePhone, setNativePhone] = useState(false);

  useEffect(() => {
    if (status === "authenticated") router.replace("/(tenant)/home");
  }, [router, status]);

  const beginSignIn = async () => {
    setSubmitting(true);
    try { await signIn(); } finally { setSubmitting(false); }
  };

  if (nativeOtpEnabled && nativePhone) return <NativeOtpForm onBack={() => setNativePhone(false)} />;
  const busy = submitting || status === "loading";
  return <AuthScaffold variant="welcome">
    <View style={styles.titleGroup}>
      <Text accessibilityRole="header" style={styles.title}>ورود یا ثبت‌نام</Text>
      <Text style={styles.description}>با شماره موبایل خود وارد چارخونه شوید.</Text>
    </View>
    {error ? <Text accessibilityRole="alert" style={styles.error}>{error === "mobile_logout_pending" ? "خروج از این دستگاه انجام شده است. برای لغو نشست سرور، اتصال اینترنت لازم است؛ پس از اتصال دوباره تلاش کنید." : "ورود در حال حاضر در دسترس نیست. لطفاً دوباره تلاش کنید."}</Text> : null}
    <AppButton style={[styles.button, (busy || status === "config-error") && styles.disabled]} labelStyle={styles.buttonLabel} disabled={busy || status === "config-error"} onPress={nativeOtpEnabled ? () => setNativePhone(true) : beginSignIn}>
      {busy ? "در حال آماده‌سازی…" : "ورود با شماره موبایل"}
    </AppButton>
  </AuthScaffold>;
}

const styles = StyleSheet.create({
  titleGroup: { width: "100%", gap: 8, alignItems: "center", marginTop: 16, marginBottom: 8 },
  title: { width: "100%", color: colors.page, fontFamily: fonts.bold, fontSize: 24, lineHeight: 36, textAlign: "center", writingDirection: "rtl" },
  description: { width: "100%", color: colors.border, fontFamily: fonts.regular, fontSize: 15, lineHeight: 26, textAlign: "center", writingDirection: "rtl" },
  error: { width: "100%", color: "#FCA5A5", fontFamily: fonts.medium, fontSize: 13, lineHeight: 22, textAlign: "center", writingDirection: "rtl" },
  button: { backgroundColor: colors.accent, height: 52, borderRadius: 12, marginTop: 12 },
  buttonLabel: { color: colors.primary, fontFamily: fonts.bold, fontSize: 16 },
  disabled: { opacity: 0.6 },
});

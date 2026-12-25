import { Redirect } from "expo-router";
import { ActivityIndicator, Platform, StyleSheet, Text, View } from "react-native";
import { AuthScaffold } from "@/components/AuthScaffold";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { callbackDestination } from "@/auth/mobileAuthorization";
import { colors, fonts } from "@/theme";

function LiveCallback() {
  const { status, signInPending } = useMobileAuth();
  const destination = callbackDestination(status, signInPending);
  if (destination === "home") return <Redirect href="/(tenant)/home" />;
  if (destination === "login") return <Redirect href="/(auth)/login" />;
  // Never render the OAuth code, error description or callback URL. The
  // initiating AuthSession owns PKCE/state verification and token storage.
  return <AuthScaffold><View style={styles.wait}><ActivityIndicator color={colors.page} />
    <Text accessibilityLiveRegion="polite" style={styles.text}>در حال تکمیل ورود امن به چارخونه...</Text>
  </View></AuthScaffold>;
}

export default function CallbackScreen() {
  const demo = (Platform.OS === "web" && process.env.EXPO_PUBLIC_CHARKHOONE_MOCK_PREVIEW === "1") ||
    (Platform.OS === "android" && process.env.EXPO_PUBLIC_CHARKHOONE_DEMO_APK === "1");
  return demo ? <Redirect href="/preview/login" /> : <LiveCallback />;
}

const styles = StyleSheet.create({
  wait: { width: "100%", paddingVertical: 32, gap: 16, alignItems: "center" },
  text: { color: colors.page, fontFamily: fonts.medium, textAlign: "center", writingDirection: "rtl" },
});

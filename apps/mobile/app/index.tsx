import { Redirect } from "expo-router";
import { Platform } from "react-native";
import { useMobileAuth } from "@/auth/MobileAuthProvider";

function LiveIndex() {
  const { status } = useMobileAuth();
  return <Redirect href={status === "authenticated" ? "/(tenant)/home" : "/(auth)/login"} />;
}

export default function Index() {
  // The separately labeled demo APK opts into the isolated MOCK walkthrough.
  // Normal production builds still start at the real OIDC login. The
  // explicitly opted-in web preview must also work when statically exported.
  const previewWeb = Platform.OS === "web" &&
    process.env.EXPO_PUBLIC_CHARKHOONE_MOCK_PREVIEW === "1";
  const demoApk = Platform.OS === "android" && process.env.EXPO_PUBLIC_CHARKHOONE_DEMO_APK === "1";
  return previewWeb || demoApk ? <Redirect href="/preview/login" /> : <LiveIndex />;
}

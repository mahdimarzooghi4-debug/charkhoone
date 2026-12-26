import { Stack, useSegments } from "expo-router";
import { MobileAuthProvider, useMobileAuth } from "@/auth/MobileAuthProvider";
import { ACCOUNT_SCREEN_NAMES, SIGN_IN_SCREEN_NAMES, LEGAL_SCREEN_NAMES, COMMON_SCREEN_NAMES, navigationAccess } from "@/auth/navigationPolicy";
import type { MobileAuthStatus } from "@/auth/mobileAuthorization";
import { StatusBar } from "expo-status-bar";
import { I18nManager, Platform } from "react-native";
import {
  useFonts,
  Vazirmatn_400Regular,
  Vazirmatn_500Medium,
  Vazirmatn_600SemiBold,
  Vazirmatn_700Bold,
} from "@expo-google-fonts/vazirmatn";

I18nManager.allowRTL(true);

function AuthenticatedStack({ status, preview = false }: { status: MobileAuthStatus; preview?: boolean }) {
  const access = navigationAccess(status, preview);
  return <>
    <StatusBar style="light" />
    <Stack screenOptions={{ headerShown: false, animation: "none", gestureEnabled: false, contentStyle: { backgroundColor: "#0D3B36" } }}>
      {/* Expo Router removes *all* history and preloaded entries of a screen
          when its guard turns false. A replace() of the visible screen cannot
          do this. Keep home/login first so the respective fallback is safe. */}
      <Stack.Protected guard={access.account}>
        {ACCOUNT_SCREEN_NAMES.map(name => <Stack.Screen key={name} name={name} />)}
      </Stack.Protected>
      <Stack.Protected guard={access.signIn}>
        {SIGN_IN_SCREEN_NAMES.map(name => <Stack.Screen key={name} name={name} />)}
      </Stack.Protected>
      <Stack.Protected guard={access.legal}>
        {LEGAL_SCREEN_NAMES.map(name => <Stack.Screen key={name} name={name} />)}
      </Stack.Protected>
      {COMMON_SCREEN_NAMES.map(name => <Stack.Screen key={name} name={name} />)}
    </Stack>
  </>;
}

function LiveNavigator() {
  const { status } = useMobileAuth();
  return <AuthenticatedStack status={status} />;
}

export default function RootLayout() {
  const segments = useSegments();
  const [loaded] = useFonts({
    Vazirmatn_400Regular,
    Vazirmatn_500Medium,
    Vazirmatn_600SemiBold,
    Vazirmatn_700Bold,
  });

  if (!loaded) return null;

  // The MOCK walkthrough is intentionally isolated from OIDC/API runtime.
  // It must also never mount a live protected route without its provider.
  if (segments[0] === "preview") return <AuthenticatedStack status="unauthenticated" preview />;
  // Legal pages remain inside the same live auth provider and navigator.
  // The opted-in demo entry must not initialize real OIDC even on "/".
  const previewBundle =
    (Platform.OS === "web" && process.env.EXPO_PUBLIC_CHARKHOONE_MOCK_PREVIEW === "1") ||
    (Platform.OS === "android" && process.env.EXPO_PUBLIC_CHARKHOONE_DEMO_APK === "1");
  if (previewBundle) return <AuthenticatedStack status="unauthenticated" preview />;

  return (
    <MobileAuthProvider>
      <LiveNavigator />
    </MobileAuthProvider>
  );
}

import { useEffect } from "react";
import { StyleSheet, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { useRouter } from "expo-router";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { AppButton } from "@/components/AppButton";
import { AppHeader } from "@/components/AppHeader";
import { colors, fonts, radii } from "@/theme";

type Props = {
  title: string;
};

/**
 * Direct links to all legacy mobile financial, contract, identity and
 * profile prototypes must fail closed. Only authenticated API/OIDC pages
 * can report persisted identity, contract, payment and financing evidence.
 */
export function LegacyTenantRouteUnavailable({ title }: Props) {
  const router = useRouter();
  const { status } = useMobileAuth();

  useEffect(() => {
    if (status === "unauthenticated" || status === "config-error") {
      router.replace("/(auth)/login");
    }
  }, [router, status]);

  if (status !== "authenticated") {
    return null;
  }

  return (
    <SafeAreaView style={styles.safe}>
      <AppHeader title={title} />
      <View style={styles.content}>
        <View style={styles.card}>
          <Text style={styles.heading}>این بخش در حال حاضر در دسترس نیست</Text>
          <Text style={styles.body}>برای پیگیری قراردادها و دریافت و پرداخت، از گزینه‌های زیر استفاده کنید.</Text>
        </View>
        <AppButton onPress={() => router.replace("/(tenant)/home")}>بازگشت به خانه</AppButton>
        <AppButton variant="outline" onPress={() => router.replace("/(tenant)/payments")}>
          مشاهدهٔ پرداخت‌های ثبت‌شده
        </AppButton>
        <AppButton variant="outline" onPress={() => router.replace("/(shared)/contracts")}>
          مشاهدهٔ قراردادهای ثبت‌شده
        </AppButton>
      </View>
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  content: { padding: 16, gap: 12 },
  card: { backgroundColor: colors.surface, borderWidth: 1, borderColor: colors.border, borderRadius: radii.lg, padding: 18, gap: 12 },
  heading: { color: colors.primary, fontFamily: fonts.bold, fontSize: 17, textAlign: "right", writingDirection: "rtl" },
  body: { color: colors.text, fontFamily: fonts.regular, fontSize: 13, lineHeight: 23, textAlign: "right", writingDirection: "rtl" },
});

// Shared legacy owner/auth/contract routes use the same authenticated fail-closed boundary.
export const LegacyMobileRouteUnavailable = LegacyTenantRouteUnavailable;

import type { PropsWithChildren, ReactNode } from "react";
import { KeyboardAvoidingView, Platform, ScrollView, StyleSheet, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { BrandLogo } from "@/components/BrandLogo";
import { LegalText } from "@/components/LegalText";
import { colors } from "@/theme";

type AuthScaffoldProps = PropsWithChildren<{ footer?: ReactNode; variant?: "default" | "welcome" }>;

export function AuthScaffold({ children, footer, variant = "default" }: AuthScaffoldProps) {
  const welcome = variant === "welcome";
  return (
    <SafeAreaView style={styles.safe}>
      <KeyboardAvoidingView behavior={Platform.OS === "ios" ? "padding" : undefined} style={styles.keyboard}>
        <ScrollView keyboardShouldPersistTaps="handled" showsVerticalScrollIndicator={false} contentContainerStyle={[styles.content, welcome && styles.welcomeContent]}>
          {welcome && <View style={styles.spacer} />}
          {welcome ? <View style={styles.welcomeBrand}><BrandLogo variant="hero" /></View> : <BrandLogo variant="hero" />}
          {welcome ? <View style={styles.welcomeGroup}>{children}</View> : children}
          <View style={styles.spacer} />
          {footer ?? <LegalText />}
        </ScrollView>
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: colors.primary },
  keyboard: { flex: 1 },
  content: { flexGrow: 1, paddingHorizontal: 20, paddingTop: 12, paddingBottom: 24, alignItems: "flex-end" },
  spacer: { flex: 1, minHeight: 24 },
  welcomeContent: { alignItems: "center", paddingHorizontal: 24 },
  welcomeBrand: { width: "100%", maxWidth: 280 },
  welcomeGroup: { width: "100%", maxWidth: 400, gap: 12, alignItems: "center" },
});

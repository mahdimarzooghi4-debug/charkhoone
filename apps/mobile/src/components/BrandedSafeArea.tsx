import { StyleSheet, View, type ViewProps } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { colors } from "@/theme";

export function BrandedSafeArea({ children, style, ...props }: ViewProps) {
  return <View style={styles.root}>
    <SafeAreaView edges={["top"]} style={styles.status} />
    <SafeAreaView edges={["left", "right", "bottom"]} style={[styles.body, style]} {...props}>{children}</SafeAreaView>
  </View>;
}
const styles = StyleSheet.create({
  root: { flex: 1, backgroundColor: colors.primary },
  status: { backgroundColor: colors.primary },
  body: { flex: 1, backgroundColor: colors.page },
});
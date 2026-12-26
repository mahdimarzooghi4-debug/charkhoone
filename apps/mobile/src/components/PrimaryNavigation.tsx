import { useRouter } from "expo-router";
import { Pressable, StyleSheet, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { FigmaSvg } from "@/components/FigmaSvg";
import { figmaAssets } from "@/figmaAssets";
import { colors, fonts } from "@/theme";

const tabs = [
  { key: "profile", label: "حساب من", icon: figmaAssets.user, route: "/(shared)/profile" },
  { key: "contracts", label: "قراردادها", icon: figmaAssets.fileText, route: "/(shared)/contracts" },
  { key: "payments", label: "دریافت و پرداخت", icon: figmaAssets.creditCard, route: "/(tenant)/payments" },
  { key: "home", label: "خانه", icon: figmaAssets.home, route: "/(tenant)/home" },
] as const;
export type PrimaryTab = (typeof tabs)[number]["key"];

export function PrimaryNavigation({ active, returnToTab = false }: { active: PrimaryTab; returnToTab?: boolean }) {
  const router = useRouter();
  return <View style={styles.bar} accessibilityRole="tablist">
    {tabs.map(tab => {
      const selected = tab.key === active;
      return <Pressable key={tab.key} accessibilityRole="tab"
        accessibilityState={{ selected }} accessibilityLabel={tab.label}
        onPress={() => { if (!selected || returnToTab) router.replace(tab.route); }} style={styles.item}>
        <FigmaSvg uri={tab.icon} width={23} height={23} tintColor={selected ? colors.accent : "#667571"} />
        <Text style={[styles.label, selected && styles.selected]}>{tab.label}</Text>
      </Pressable>;
    })}
  </View>;
}

const styles = StyleSheet.create({
  bar: { minHeight: 66, backgroundColor: colors.page, borderTopWidth: 1, borderColor: colors.border, paddingHorizontal: 8, paddingVertical: 8, flexDirection: "row", direction: "ltr" },
  item: { flex: 1, minHeight: 48, alignItems: "center", justifyContent: "center", gap: 4 },
  label: { color: "#667571", fontFamily: fonts.medium, fontSize: 11, textAlign: "center", writingDirection: "rtl" },
  selected: { color: "#A45100", fontFamily: fonts.bold },
});

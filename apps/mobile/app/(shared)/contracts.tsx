import { useEffect, useState } from "react";
import { Pressable, ScrollView, StyleSheet, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { SafeAreaView } from "react-native-safe-area-context";
import { useRouter } from "expo-router";
import { formatRial } from "@/api/mobileApi";
import { useMobileBootstrap } from "@/api/useMobileBootstrap";
import { PrimaryNavigation } from "@/components/PrimaryNavigation";
import { filterCustomerContracts, type ContractRoleFilter, type ContractStatusFilter } from "@/api/customerBrowse";
import { contractLifecycleLabel } from "@/api/contractFundingData";
import { colors, fonts, radii } from "@/theme";

export default function ContractsOverviewScreen() {
  const router = useRouter();
  const { status, data, error, loading } = useMobileBootstrap();

  const [role, setRole] = useState<ContractRoleFilter>("all");
  const [state, setState] = useState<ContractStatusFilter>("all");
  useEffect(() => {
    if (status === "unauthenticated" || status === "config-error") {
      router.replace("/(auth)/login");
    }
  }, [router, status]);

  const visible = !loading && !error && status === "authenticated" && data ? filterCustomerContracts(data.contracts, role, state) : [];
  if (status !== "authenticated") return null;
  return (
    <SafeAreaView style={styles.safe}>
      <ScrollView contentContainerStyle={styles.scroll} showsVerticalScrollIndicator={false}>
        <View style={styles.headerArea}>
          <Text style={styles.title}>قراردادهای من</Text>
          <Text style={styles.subtitle}>
            قراردادهای مالک و مستأجر شما
          </Text>
        </View>

        <Pressable accessibilityRole="button" style={styles.ownerLink} onPress={() => router.push("/(shared)/contract-tracking")}>
          <Text style={styles.ownerLinkText}>ثبت و پیگیری قرارداد</Text>
        </Pressable>
        <View style={styles.card}>
          <Text style={styles.cardTitle}>فیلتر نقش و وضعیت (حداکثر ۲۰ قرارداد اخیر)</Text>
          <View style={styles.filterRow}>{(["all","Tenant","Owner"] as const).map(item=><Pressable key={item} accessibilityRole="button" accessibilityState={{selected:role===item}} style={[styles.filter,role===item&&styles.selected]} onPress={()=>setRole(item)}><Text style={[styles.label,role===item&&styles.selectedText]}>{item==="all"?"همه نقش‌ها":item==="Tenant"?"مستأجر":"مالک"}</Text></Pressable>)}</View>
          <View style={styles.filterRow}>{(["all","Active","Other"] as const).map(item=><Pressable key={item} accessibilityRole="button" accessibilityState={{selected:state===item}} style={[styles.filter,state===item&&styles.selected]} onPress={()=>setState(item)}><Text style={[styles.label,state===item&&styles.selectedText]}>{item==="all"?"همه وضعیت‌ها":item==="Active"?"فعال":"سایر وضعیت‌ها"}</Text></Pressable>)}</View>
        </View>
        {loading ? <Text style={styles.stateText}>در حال دریافت قراردادها...</Text> : null}
        {error ? <Text style={styles.errorText}>دریافت قراردادها ناموفق بود. دوباره تلاش کنید.</Text> : null}

        {!loading && !error && data?.contracts.length === 0 ? (
          <View style={styles.card}>
            <Text style={styles.cardTitle}>قراردادی ثبت نشده است</Text>
            <Text style={styles.stateText}>برای شروع، قرارداد خود را ثبت کنید.</Text>
          </View>
        ) : null}

        {!loading && !error && data && data.contracts.length > 0 && visible.length === 0 && <View style={styles.card}><Text style={styles.label}>قراردادی مطابق فیلترها یافت نشد.</Text></View>}
        {visible.map((contract) => (
          <View key={contract.contractId} style={styles.card}>
            <View style={styles.badgeRow}>
              <View style={styles.badge}>
                <Text style={styles.badgeText}>{contract.role === "Tenant" ? "مستأجر" : "مالک"}</Text>
              </View>
              <Text style={styles.status}>{contractLifecycleLabel(contract.status)}</Text>
            </View>



            <View style={styles.row}>
              <Text style={styles.value}>
                {contract.monthlyRentRial ? formatRial(contract.monthlyRentRial) : "ثبت نشده"}
              </Text>
              <Text style={styles.label}>اجاره ماهانه</Text>
            </View>

            {contract.role === "Owner" ? (
              <Pressable
                accessibilityRole="button"
                style={styles.ownerLink}
                onPress={() => router.push({
                  pathname: "/(owner)/contract-active",
                  params: { contractId: contract.contractId },
                })}
              >
                <Text style={styles.ownerLinkText}>مشاهده شرایط معتبر قرارداد مالک</Text>
              </Pressable>
            ) : (
              <Pressable accessibilityRole="button" style={styles.ownerLink} onPress={()=>router.push({pathname:"/(shared)/tenant-contract-terms",params:{contractId:contract.contractId}})}>
                <Text style={styles.ownerLinkText}>مشاهده شرایط معتبر قرارداد مستأجر</Text>
              </Pressable>
            )}
            <Pressable accessibilityRole="button" style={styles.ownerLink} onPress={() => router.push({ pathname: "/(tenant)/payments", params: { contractId: contract.contractId } })}>
              <Text style={styles.ownerLinkText}>وضعیت مالی و تسویه قرارداد</Text>
            </Pressable>
            <Pressable accessibilityRole="button" style={styles.ownerLink} onPress={() => router.push({ pathname: "/(shared)/contract-confirmation", params: { contractId: contract.contractId } })}>
              <Text style={styles.ownerLinkText}>بررسی و تأیید نهایی قرارداد</Text>
            </Pressable>

          </View>
        ))}
      </ScrollView>
      <PrimaryNavigation active="contracts" />
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  filterRow:{flexDirection:"row-reverse",direction:"ltr",gap:8,flexWrap:"wrap"},
  filter:{flexGrow:1,alignItems:"center",borderColor:colors.border,borderRadius:radii.md,borderWidth:1,padding:12},
  selected:{backgroundColor:colors.primary,borderColor:colors.primary},
  selectedText:{color:colors.page},
  safe: { flex: 1, backgroundColor: colors.primary },
  scroll: { paddingHorizontal: 16, paddingTop: 18, paddingBottom: 32, gap: 14 },
  headerArea: { gap: 6, alignItems: "flex-end", marginBottom: 8 },
  title: { color: colors.page, fontFamily: fonts.bold, fontSize: 22, textAlign: "right", writingDirection: "rtl" },
  subtitle: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, lineHeight: 20, textAlign: "right", writingDirection: "rtl" },
  stateText: { color: colors.muted, fontFamily: fonts.regular, fontSize: 12, lineHeight: 19, textAlign: "right", writingDirection: "rtl" },
  errorText: { color: "#FCA5A5", fontFamily: fonts.medium, fontSize: 12, lineHeight: 19, textAlign: "right", writingDirection: "rtl" },
  card: { backgroundColor: colors.surface, borderWidth: 1, borderColor: colors.border, borderRadius: radii.lg, padding: 16, gap: 12 },
  cardTitle: { color: colors.text, fontFamily: fonts.semibold, fontSize: 15, textAlign: "right", writingDirection: "rtl" },
  badgeRow: { flexDirection: "row", alignItems: "center", justifyContent: "space-between" },
  badge: { backgroundColor: colors.successSoft, borderRadius: radii.sm, paddingHorizontal: 10, paddingVertical: 5 },
  badgeText: { color: colors.primary, fontFamily: fonts.semibold, fontSize: 11, writingDirection: "rtl" },
  status: { color: colors.text, fontFamily: fonts.semibold, fontSize: 13 },
  row: { flexDirection: "row", alignItems: "center", justifyContent: "space-between", gap: 12 },
  label: { color: colors.muted, fontFamily: fonts.regular, fontSize: 11, textAlign: "right", writingDirection: "rtl" },
  value: { flex: 1, color: colors.primary, fontFamily: fonts.medium, fontSize: 12, textAlign: "left" },
  id: { flex: 1, color: colors.muted, fontFamily: fonts.regular, fontSize: 9, textAlign: "left" },
  ownerLink: { backgroundColor: colors.successSoft, padding: 12, borderRadius: radii.md, alignItems: "center" },
  ownerLinkText: { color: colors.primary, fontFamily: fonts.semibold, fontSize: 12, writingDirection: "rtl" },
  note: { color: colors.muted, fontFamily: fonts.regular, fontSize: 10, lineHeight: 17, textAlign: "right", writingDirection: "rtl" },
});

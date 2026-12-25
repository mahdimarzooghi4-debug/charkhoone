import { useEffect, useState } from "react";
import { Image, Platform, Pressable, StyleSheet, TextInput, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import * as ImagePicker from "expo-image-picker";
import { File as LocalFile } from "expo-file-system";
import { PROFILE_PHOTO_MAX_BYTES, profilePhotoByteCount, profilePhotoMime } from "@/api/profilePhotoData";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { activateMobileAccount, getMobileAccount, removeMobileAccountPhoto, updateMobileAccountName, updateMobileAccountPhoto, type MobileAccount } from "@/api/mobileApi";
import Svg,{Path} from "react-native-svg";
import { FigmaSvg } from "@/components/FigmaSvg";
import { figmaAssets } from "@/figmaAssets";
import { colors, fonts, radii } from "@/theme";

export function EditableMobileAccount({editing,onEdit}: {editing:boolean;onEdit:()=>void}) {
  const { status, apiRequest } = useMobileAuth();
  const [account, setAccount] = useState<MobileAccount | null>(null);
  const [name, setName] = useState("");
  const [working, setWorking] = useState(false);
  const [message, setMessage] = useState("");

  useEffect(() => {
    setAccount(null);setName("");setMessage("");
    if (status !== "authenticated") return;
    let active = true;
    activateMobileAccount(apiRequest).then(() => getMobileAccount(apiRequest)).then(value => {
      if (active) { setAccount(value); setName(value.preferredName ?? ""); }
    }).catch(() => { if (active) setMessage("دریافت حساب انجام نشد. بعداً دوباره وارد صفحه شوید."); });
    return () => { active = false; };
  }, [apiRequest, status]);

  const saveName = async () => {
    if (name.trim().length < 2 || name.trim().length > 120) { setMessage("نام نمایشی باید بین ۲ تا ۱۲۰ نویسه باشد."); return; }
    setWorking(true); setMessage("");
    try { const saved=await updateMobileAccountName(apiRequest, name.trim()); setAccount(saved);setName(saved.preferredName??"");setMessage("نام نمایشی ذخیره شد."); }
    catch { setMessage("ذخیره نام انجام نشد. دوباره تلاش کنید."); }
    finally { setWorking(false); }
  };

  const pickPhoto = async () => {
    try {
      // Ask the picker for a local asset, not a base64 allocation. Check the
      // actual selected file length before reading its contents.
      const result = await ImagePicker.launchImageLibraryAsync({ mediaTypes: ["images"], allowsEditing: true, quality: 0.45, base64: false });
      if (result.canceled) return;
      const image = result.assets[0];
      if (!image) return;
      if (image.fileSize!==undefined&&image.fileSize>PROFILE_PHOTO_MAX_BYTES) {setMessage("حجم عکس نباید بیشتر از ۵۰۰ کیلوبایت باشد.");return;}
      let encoded:string;
      let mimeType:string|null;
      if(Platform.OS==="web"){
        const file=image.file;
        if(!file||!Number.isFinite(file.size)||file.size<16){setMessage("خواندن عکس ممکن نشد.");return;}
        if(file.size>PROFILE_PHOTO_MAX_BYTES){setMessage("حجم عکس نباید بیشتر از ۵۰۰ کیلوبایت باشد.");return;}
        mimeType=profilePhotoMime(file.type,image.uri);
        if(!mimeType){setMessage("فقط تصاویر JPEG، PNG یا WebP قابل انتخاب هستند.");return;}
        encoded=await new Promise<string>((resolve,reject)=>{const r=new FileReader();r.onerror=()=>reject(new Error("photo_read_failed"));r.onload=()=>typeof r.result==="string"?resolve(r.result.slice(r.result.indexOf(",")+1)):reject(new Error("photo_read_failed"));r.readAsDataURL(file);});
      } else {
        const file=new LocalFile(image.uri),size=file.size;
        if(!file.exists||!Number.isFinite(size)||size<16){setMessage("خواندن عکس ممکن نشد.");return;}
        if(size>PROFILE_PHOTO_MAX_BYTES){setMessage("حجم عکس نباید بیشتر از ۵۰۰ کیلوبایت باشد.");return;}
        mimeType=profilePhotoMime(image.mimeType||file.type,image.uri);
        if(!mimeType){setMessage("فقط تصاویر JPEG، PNG یا WebP قابل انتخاب هستند.");return;}
        encoded=await file.base64();
      }
      const bytes=profilePhotoByteCount(encoded);
      if(bytes===null||bytes<16){setMessage("خواندن عکس ممکن نشد.");return;}
      if(bytes>PROFILE_PHOTO_MAX_BYTES){setMessage("حجم عکس نباید بیشتر از ۵۰۰ کیلوبایت باشد.");return;}
      setWorking(true); setMessage("");
      setAccount(await updateMobileAccountPhoto(apiRequest, `data:${mimeType};base64,${encoded}`));
      setMessage("عکس پروفایل ذخیره شد.");
    } catch { setMessage("ذخیره عکس انجام نشد. دوباره تلاش کنید."); }
    finally { setWorking(false); }
  };

  const deletePhoto = async () => {
    setWorking(true); setMessage("");
    try { setAccount(await removeMobileAccountPhoto(apiRequest)); setMessage("عکس پروفایل حذف شد."); }
    catch { setMessage("حذف عکس انجام نشد."); }
    finally { setWorking(false); }
  };

  if (!editing) return <Pressable accessibilityRole="button" accessibilityLabel="ویرایش حساب" onPress={onEdit} style={styles.summary}>
    <View style={styles.avatar}>{account?.avatarDataUrl ? <Image source={{uri:account.avatarDataUrl}} style={styles.avatarImage} accessibilityLabel="عکس پروفایل"/> : <FigmaSvg uri={figmaAssets.user} width={30} height={30} tintColor={colors.primary}/>}</View>
    <View style={styles.summaryText}><Text style={styles.summaryName}>{account?.preferredName || "نام خود را وارد کنید"}</Text><Text style={styles.hint}>ویرایش نام و تصویر حساب</Text></View>
    <Svg width={20} height={20} viewBox="0 0 24 24"><Path d="M15 5 L8 12 L15 19" fill="none" stroke={colors.primary} strokeWidth={2} strokeLinecap="round"/></Svg>
  </Pressable>;
  return <View style={styles.card}>
    <Text style={styles.title}>اطلاعات حساب</Text>
    <View style={styles.avatar}>{account?.avatarDataUrl
      ? <Image source={{ uri: account.avatarDataUrl }} style={styles.avatarImage} accessibilityLabel="عکس پروفایل" />
      : <FigmaSvg uri={figmaAssets.user} width={34} height={34} tintColor={colors.primary} />}</View>
    <Pressable accessibilityRole="button" disabled={working || !account} onPress={pickPhoto} style={styles.action}><Text style={styles.actionText}>انتخاب عکس پروفایل</Text></Pressable>
    <Text style={styles.hint}>حداکثر ۵۰۰ کیلوبایت</Text>
    {account?.avatarDataUrl ? <Pressable accessibilityRole="button" disabled={working} onPress={deletePhoto} style={styles.action}><Text style={styles.actionText}>حذف عکس</Text></Pressable> : null}
    <Text style={styles.label}>نام نمایشی</Text>
    <TextInput accessibilityLabel="نام نمایشی" value={name} onChangeText={setName} maxLength={120} placeholder="نامی که در حساب نمایش داده می‌شود" style={styles.input} />
    <Pressable accessibilityRole="button" disabled={working || !account} onPress={saveName} style={styles.action}><Text style={styles.actionText}>ذخیره نام</Text></Pressable>
    {message ? <Text accessibilityRole="alert" style={styles.message}>{message}</Text> : null}

  </View>;
}

const styles = StyleSheet.create({
  summary:{backgroundColor:colors.surface,borderRadius:radii.lg,padding:15,flexDirection:"row-reverse",direction:"ltr",alignItems:"center",gap:12},
  summaryText:{flex:1,gap:5,alignItems:"flex-end"},
  summaryName:{fontFamily:fonts.bold,color:colors.primary,fontSize:17,textAlign:"right",writingDirection:"rtl"},
  card: { backgroundColor: colors.surface, borderRadius: radii.lg, padding: 16, gap: 10, alignItems: "flex-end" },
  title: { fontFamily: fonts.semibold, fontSize: 16, color: colors.text, writingDirection: "rtl" },
  avatar: { width: 72, height: 72, backgroundColor: colors.border, borderRadius: 36, overflow: "hidden", alignItems: "center", justifyContent: "center", alignSelf: "center" },
  avatarImage: { width: 72, height: 72 }, avatarInitial: { fontFamily: fonts.medium, color: colors.primary },
  action: { width: "100%", padding: 11, backgroundColor: colors.accentSoft, borderRadius: 10, alignItems: "center" },
  actionText: { fontFamily: fonts.semibold, color: colors.primary, writingDirection: "rtl" },
  label: { fontFamily: fonts.medium, color: colors.text, writingDirection: "rtl" },
  input: { width: "100%", minHeight: 44, paddingHorizontal: 12, borderWidth: 1, borderColor: colors.border, borderRadius: 8, fontFamily: fonts.regular, writingDirection: "rtl", textAlign: "right" },
  message: { fontFamily: fonts.regular, color: colors.primary, writingDirection: "rtl" },
  hint: { fontFamily: fonts.regular, color: colors.muted, fontSize: 11, writingDirection: "rtl", textAlign: "right" },
});

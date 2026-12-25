import { useEffect, useRef, useState } from "react";
import { Pressable, StyleSheet, TextInput, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { AppButton } from "@/components/AppButton";
import { AuthScaffold } from "@/components/AuthScaffold";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { asciiDigits, type NativeOtpPrompt } from "@/auth/nativeOtp";
import { toPersianContractText } from "@/pdf/contractPdfTypes";
import { colors, fonts, radii } from "@/theme";

export function NativeOtpForm() {
  const { nativeStart, nativeAdvance, nativeCancel, signInPending, status } = useMobileAuth();
  const [mobile, setMobile] = useState("");
  const [code, setCode] = useState("");
  const [prompt, setPrompt] = useState<NativeOtpPrompt | null>(null);
  const [registering, setRegistering] = useState(false);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const pending = useRef(false);
  const mounted = useRef(true);
  useEffect(() => {
    mounted.current = true;
    return () => { mounted.current = false; nativeCancel(); };
  }, [nativeCancel]);
  const locked = busy || signInPending || status !== "unauthenticated";
  const run = async (action: () => Promise<NativeOtpPrompt | null>) => {
    if (pending.current || locked) return;
    pending.current = true;
    setBusy(true); setError("");
    try {
      const result = await action();
      if (mounted.current) { setPrompt(result); setCode(""); }
    } catch {
      nativeCancel();
      if (mounted.current) {
        setPrompt(null); setCode(""); setError("عملیات کامل نشد. لطفاً از ابتدا دوباره تلاش کنید.");
      }
    } finally { pending.current = false; if (mounted.current) setBusy(false); }
  };
  const submitMobile = () => {
    if (!/^09[0-9]{9}$/.test(mobile)) { setError("شماره موبایل را به صورت ۱۱ رقم وارد کنید."); return; }
    void run(async () => {
      const initial = await nativeStart();
      if (initial?.step !== "phone") throw new Error("native_otp_unexpected_step");
      if (registering && (await nativeAdvance("register"))?.step !== "registration-phone") throw new Error("native_otp_unexpected_step");
      const identified = await nativeAdvance("identify", mobile);
      if (identified?.step !== (registering ? "registration-start" : "start")) throw new Error("native_otp_unexpected_step");
      return nativeAdvance("send");
    });
  };
  const submitCode = () => {
    if (!/^[0-9]{6}$/.test(code)) { setError("کد تأیید ۶ رقمی را وارد کنید."); return; }
    void run(async () => {
      const next = await nativeAdvance("verify", code);
      return next?.step === "registration-created" ? nativeAdvance("finish") : next;
    });
  };
  const reset = () => {
    nativeCancel(); setPrompt(null); setCode(""); setError("");
  };
  const codeStep = prompt?.step === "code" || prompt?.step === "registration-code";
  const initialSend = prompt?.step === "start" || prompt?.step === "registration-start";
  const resendStep = prompt?.step === "resend" || prompt?.step === "registration-resend";
  const inputStep = !prompt;
  return <AuthScaffold variant="welcome">
    <View style={styles.group}>
      <Text accessibilityRole="header" style={styles.title}>
        {inputStep ? (registering ? "ثبت‌نام در چارخونه" : "ورود به چارخونه") : "تأیید شماره موبایل"}
      </Text>
      <Text style={styles.description}>{inputStep ? "شماره موبایل خود را وارد کنید." : `کد تأیید شماره ${mobile} را وارد کنید.`}</Text>
    </View>
    {inputStep ? <TextInput accessibilityLabel="شماره موبایل" editable={!locked}
      keyboardType="phone-pad" autoComplete="tel" textContentType="telephoneNumber" maxLength={11}
      value={toPersianContractText(mobile)} onChangeText={v => { setMobile(asciiDigits(v).slice(0, 11)); setError(""); }}
      placeholder="۰۹۱۲۳۴۵۶۷۸۹" placeholderTextColor={colors.muted} style={styles.input} />
      : codeStep ? <TextInput accessibilityLabel="کد تأیید" editable={!locked} keyboardType="number-pad"
          autoComplete="sms-otp" textContentType="oneTimeCode" maxLength={6}
          value={toPersianContractText(code)} onChangeText={v => { setCode(asciiDigits(v).slice(0, 6)); setError(""); }}
          placeholder="••••••" placeholderTextColor={colors.muted} style={[styles.input, styles.code]} /> : null}
    {status === "config-error" ? <Text accessibilityRole="alert" style={styles.info}>ورود در حال حاضر در دسترس نیست. اتصال اینترنت را بررسی و اپ را دوباره باز کنید.</Text> : null}
    {error || prompt?.message ? <Text accessibilityRole="alert" style={styles.info}>{error || prompt?.message}</Text> : null}
    <AppButton style={[styles.primary, locked && styles.disabled]} labelStyle={styles.buttonLabel} disabled={locked}
      onPress={inputStep ? submitMobile : codeStep ? submitCode : () => {
        if (initialSend || resendStep) void run(() => nativeAdvance(initialSend ? "send" : "resend"));
      }}>
      {status === "config-error" ? "ورود در دسترس نیست" : locked ? "در حال انجام…" : inputStep || initialSend || resendStep ? "دریافت کد تأیید" : "تأیید و ورود"}
    </AppButton>
    {codeStep ? <AppButton disabled={locked} style={styles.secondary} onPress={() => void run(() => nativeAdvance("resend"))}>ارسال مجدد کد</AppButton> : null}
    {inputStep ? <AppButton style={styles.secondary} disabled={locked} onPress={() => { setRegistering(v => !v); setError(""); }}>
      {registering ? "قبلاً ثبت‌نام کرده‌ام" : "ثبت‌نام مالک یا مستأجر"}
    </AppButton> : <Pressable accessibilityRole="button" disabled={locked} onPress={reset}><Text style={styles.link}>تغییر شماره موبایل</Text></Pressable>}
  </AuthScaffold>;
}

const styles = StyleSheet.create({
  group: { width: "100%", gap: 8, marginTop: 16 },
  title: { color: colors.page, fontFamily: fonts.bold, fontSize: 24, textAlign: "right", writingDirection: "rtl" },
  description: { color: colors.border, fontFamily: fonts.regular, fontSize: 14, lineHeight: 25, textAlign: "right", writingDirection: "rtl" },
  input: { width: "100%", minHeight: 54, borderRadius: radii.md, backgroundColor: colors.surface, borderColor: colors.border, borderWidth: 1, paddingHorizontal: 16, color: colors.text, fontFamily: fonts.medium, fontSize: 17, textAlign: "center", writingDirection: "ltr" },
  code: { letterSpacing: 8, fontSize: 24 },
  info: { color: colors.page, fontFamily: fonts.medium, fontSize: 13, lineHeight: 22, textAlign: "right", writingDirection: "rtl", width: "100%" },
  primary: { backgroundColor: colors.accent, minHeight: 52, borderRadius: radii.md },
  secondary: { backgroundColor: colors.surface, minHeight: 48 },
  buttonLabel: { color: colors.primary, fontFamily: fonts.bold, fontSize: 16 },
  link: { fontFamily: fonts.medium, color: colors.page, fontSize: 13, textDecorationLine: "underline" },
  disabled: { opacity: 0.6 },
});

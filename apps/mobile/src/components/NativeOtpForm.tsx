import { useEffect, useRef, useState } from "react";
import { Pressable, StyleSheet, TextInput, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { AppButton } from "@/components/AppButton";
import { AuthScaffold } from "@/components/AuthScaffold";
import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { asciiDigits, type NativeOtpPrompt } from "@/auth/nativeOtp";
import { newSmsCaptureId, startSmsCapture, stopSmsCapture, subscribeSmsCode } from "@/auth/smsRetriever";
import { toPersianContractText } from "@/pdf/contractPdfTypes";
import { colors, fonts, radii } from "@/theme";

export function NativeOtpForm({onBack}: {onBack?: () => void}) {
  const { nativeStart, nativeAdvance, nativeCancel, signInPending, status } = useMobileAuth();
  const [mobile, setMobile] = useState("");
  const [code, setCode] = useState("");
  const [prompt, setPrompt] = useState<NativeOtpPrompt | null>(null);
  const [registering, setRegistering] = useState(false);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const pending = useRef(false);
  const mounted = useRef(true);
  const codeInput = useRef<TextInput>(null);
  const smsCapture = useRef<{ id: string; code: string } | null>(null);
  const codePromptReady = useRef(false);
  const clearSms = () => {
    const old = smsCapture.current;
    smsCapture.current = null;
    codePromptReady.current = false;
    if (old) void stopSmsCapture(old.id);
  };
  const prepareSms = async () => {
    clearSms();
    const id = newSmsCaptureId();
    smsCapture.current = { id, code: "" };
    const ready = await startSmsCapture(id);
    if (!ready || !mounted.current || smsCapture.current?.id !== id) {
      if (smsCapture.current?.id === id) smsCapture.current = null;
      void stopSmsCapture(id);
    }
  };
  useEffect(() => {
    mounted.current = true;
    const subscription = subscribeSmsCode(event => {
      const current = smsCapture.current;
      if (!mounted.current || !current || current.id !== event.id || !/^[0-9]{6}$/.test(event.code)) return;
      current.code = event.code;
      if (codePromptReady.current && !pending.current) {
        setCode(previous => previous || event.code);
        clearSms();
      }
    });
    return () => { mounted.current = false; subscription?.remove(); clearSms(); nativeCancel(); };
  }, [nativeCancel]);
  const locked = busy || signInPending || status !== "unauthenticated";
  const run = async (action: () => Promise<NativeOtpPrompt | null>) => {
    if (pending.current || locked) return;
    pending.current = true;
    setBusy(true); setError("");
    try {
      const result = await action();
      if (mounted.current) {
        const ready = result?.step === "code" || result?.step === "registration-code";
        codePromptReady.current = ready;
        const captured = ready ? smsCapture.current?.code : undefined;
        setPrompt(result); setCode(captured || "");
        if (!ready || captured) clearSms();
      }
    } catch {
      clearSms(); nativeCancel();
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
      await prepareSms();
      return nativeAdvance("send");
    });
  };
  const submitCode = () => {
    if (!/^[0-9]{6}$/.test(code)) { setError("کد تأیید ۶ رقمی را وارد کنید."); return; }
    clearSms();
    void run(async () => {
      const next = await nativeAdvance("verify", code);
      return next?.step === "registration-created" ? nativeAdvance("finish") : next;
    });
  };
  const reset = () => {
    clearSms(); nativeCancel(); setPrompt(null); setCode(""); setError("");
  };
  const codeStep = prompt?.step === "code" || prompt?.step === "registration-code";
  const initialSend = prompt?.step === "start" || prompt?.step === "registration-start";
  const resendStep = prompt?.step === "resend" || prompt?.step === "registration-resend";
  const inputStep = !prompt;
  useEffect(() => { if (codeStep && !locked) codeInput.current?.focus(); }, [codeStep, locked]);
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
      : codeStep ? <Pressable accessible={false} accessibilityRole="none" style={styles.codeWrap} onPress={() => codeInput.current?.focus()}>
        <TextInput ref={codeInput} accessibilityLabel="کد تأیید شش رقمی" editable={!locked} keyboardType="number-pad"
          autoComplete="sms-otp" textContentType="oneTimeCode" importantForAutofill="yes" maxLength={6}
          value={code} onChangeText={v => { setCode(asciiDigits(v).replace(/[^0-9]/g, "").slice(0, 6)); setError(""); }}
          caretHidden underlineColorAndroid="transparent" style={styles.codeInput} />
        <View pointerEvents="none" accessibilityElementsHidden importantForAccessibility="no-hide-descendants" style={styles.codeRow}>
          {Array.from({length:6}, (_, i) => <View key={i} style={[styles.digit, i === Math.min(code.length,5) && styles.digitActive]}>
            <Text style={styles.digitText}>{code[i] || " "}</Text>
          </View>)}
        </View>
      </Pressable> : null}
    {status === "config-error" ? <Text accessibilityRole="alert" style={styles.info}>ورود در حال حاضر در دسترس نیست. اتصال اینترنت را بررسی و اپ را دوباره باز کنید.</Text> : null}
    {error || prompt?.message ? <Text accessibilityRole="alert" style={styles.info}>{error || prompt?.message}</Text> : null}
    <AppButton style={[styles.primary, locked && styles.disabled]} labelStyle={styles.buttonLabel} disabled={locked}
      onPress={inputStep ? submitMobile : codeStep ? submitCode : () => {
        if (initialSend || resendStep) void run(async () => {
          await prepareSms(); return nativeAdvance(initialSend ? "send" : "resend");
        });
      }}>
      {status === "config-error" ? "ورود در دسترس نیست" : locked ? "در حال انجام…" : inputStep || initialSend || resendStep ? "دریافت کد تأیید" : "تأیید و ورود"}
    </AppButton>
    {codeStep ? <AppButton disabled={locked} style={styles.secondary} onPress={() => void run(async () => { await prepareSms(); return nativeAdvance("resend"); })}>ارسال مجدد کد</AppButton> : null}
    {inputStep ? <AppButton style={styles.secondary} disabled={locked} onPress={() => { setRegistering(v => !v); setError(""); }}>
      {registering ? "قبلاً ثبت‌نام کرده‌ام" : "ثبت‌نام مالک یا مستأجر"}
    </AppButton> : <Pressable accessibilityRole="button" disabled={locked} onPress={reset}><Text style={styles.link}>تغییر شماره موبایل</Text></Pressable>}
    {inputStep && onBack && <Pressable accessibilityRole="button" disabled={locked} onPress={onBack}><Text style={styles.link}>بازگشت</Text></Pressable>}
  </AuthScaffold>;
}

const styles = StyleSheet.create({
  group: { width: "100%", gap: 8, marginTop: 16 },
  title: { color: colors.page, fontFamily: fonts.bold, fontSize: 24, textAlign: "right", writingDirection: "rtl" },
  description: { color: colors.border, fontFamily: fonts.regular, fontSize: 14, lineHeight: 25, textAlign: "right", writingDirection: "rtl" },
  input: { width: "100%", minHeight: 54, borderRadius: radii.md, backgroundColor: colors.surface, borderColor: colors.border, borderWidth: 1, paddingHorizontal: 16, color: colors.text, fontFamily: fonts.medium, fontSize: 17, textAlign: "center", writingDirection: "ltr" },
  codeWrap: { width: "100%", position:"relative", height:58, overflow:"hidden" },
  codeRow: { position:"relative", zIndex:1, width:"100%", backgroundColor:colors.primary, flexDirection:"row", direction:"ltr", gap:6, height:58 },
  digit: { flex:1, backgroundColor:colors.surface, borderRadius:10, borderWidth:1, borderColor:colors.border, alignItems:"center", justifyContent:"center" },
  digitActive: { borderWidth:2, borderColor:colors.accent },
  digitText: { fontFamily:fonts.bold, fontSize:25, color:colors.primary, writingDirection:"ltr" },
  codeInput: { position:"absolute", zIndex:0, top:0, left:0, right:0, bottom:0, color:"transparent", backgroundColor:"transparent", fontSize:20, writingDirection:"ltr", textAlign:"left" },
  info: { color: colors.page, fontFamily: fonts.medium, fontSize: 13, lineHeight: 22, textAlign: "right", writingDirection: "rtl", width: "100%" },
  primary: { backgroundColor: colors.accent, minHeight: 52, borderRadius: radii.md },
  secondary: { backgroundColor: colors.surface, minHeight: 48 },
  buttonLabel: { color: colors.primary, fontFamily: fonts.bold, fontSize: 16 },
  link: { fontFamily: fonts.medium, color: colors.page, fontSize: 13, textDecorationLine: "underline" },
  disabled: { opacity: 0.6 },
});

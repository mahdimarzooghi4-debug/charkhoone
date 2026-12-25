// First-party authorization challenge; deliberately separate from browser auth.
// The issuer owns OTP, registration, rate limits, role admission and code issuance.
export type NativeOtpStep = "phone" | "start" | "code" | "resend" | "registration-phone" |
  "registration-start" | "registration-code" | "registration-resend" | "registration-created";
export type NativeOtpPrompt = { step: NativeOtpStep; message: string };
export type NativeOtpOperation = "identify" | "register" | "send" | "resend" | "verify" | "finish";
const steps = new Set<string>(["phone", "start", "code", "resend", "registration-phone",
  "registration-start", "registration-code", "registration-resend", "registration-created"]);
const capabilityPattern = /^[A-Za-z0-9_-]{43}$/;
export function asciiDigits(value: string) {
  return value.replace(/[۰-۹٠-٩]/gu, d => String(d.charCodeAt(0) - (d.charCodeAt(0) >= 1776 ? 1776 : 1632)))
    .replace(/[^0-9]/gu, "");
}
export function nativeOtpEndpoint(issuer: URL) {
  if (issuer.protocol !== "https:" && !(issuer.protocol === "http:" && ["localhost", "127.0.0.1"].includes(issuer.hostname))) {
    throw new Error("native_otp_issuer_invalid");
  }
  if (issuer.username || issuer.password || issuer.search || issuer.hash || !/^\/realms\/[A-Za-z0-9_-]+\/?$/.test(issuer.pathname)) {
    throw new Error("native_otp_issuer_invalid");
  }
  return new URL(issuer.pathname.replace(/\/$/, "") + "/charkhoone-native-otp/authorization-challenge", issuer.origin);
}

type Transport = (url: string, init: { method: "POST"; headers: Record<string, string>; body: string;
  redirect: "error"; credentials: "omit" }) => Promise<{ ok: boolean; url: string; redirected: boolean; json(): Promise<unknown> }>;

export class NativeOtpAttempt {
  private capability: string | null = null;
  private active = true;
  private pending = false;
  private started = false;
  private step: NativeOtpStep | null = null;
  private readonly endpoint: URL;

  private readonly state: string;
  private readonly challenge: string;
  private readonly transport: Transport;
  private readonly exchange: (code: string) => Promise<void>;
  constructor(issuer: URL, state: string, challenge: string, transport: Transport, exchange: (code: string) => Promise<void>) {
    this.state = state; this.challenge = challenge; this.transport = transport; this.exchange = exchange;
    if (!capabilityPattern.test(state) || !capabilityPattern.test(challenge)) throw new Error("native_otp_pkce_invalid");
    this.endpoint = nativeOtpEndpoint(issuer);
  }
  cancel() { this.active = false; this.capability = null; this.step = null; }
  async start(): Promise<NativeOtpPrompt | null> {
    if (!this.active || this.pending || this.started) throw new Error("native_otp_attempt_invalid");
    this.started = true;
    return this.request({ client_id: "charkhoone-mobile", redirect_uri: "charkhoone://auth/callback",
      response_type: "code", scope: "openid profile offline_access", state: this.state,
      code_challenge: this.challenge, code_challenge_method: "S256", prompt: "login" });
  }
  async advance(operation: NativeOtpOperation, value?: string): Promise<NativeOtpPrompt | null> {
    if (!this.active || this.pending || !this.capability || !this.step) throw new Error("native_otp_attempt_invalid");
    const step = this.step;
    const valid = operation === "register" ? step === "phone" :
      operation === "identify" ? step === "phone" || step === "registration-phone" :
      operation === "send" ? step === "start" || step === "registration-start" :
      operation === "verify" ? step === "code" || step === "registration-code" :
      operation === "resend" ? ["code", "resend", "registration-code", "registration-resend"].includes(step) :
      operation === "finish" ? step === "registration-created" : false;
    if (!valid) throw new Error("native_otp_step_invalid");
    const field = operation === "identify" ? "mobile" : operation === "verify" ? "code" : null;
    if (field && !(field === "mobile" ? /^09[0-9]{9}$/ : /^[0-9]{6}$/).test(value ?? "")) throw new Error("native_otp_input_invalid");
    if (!field && value !== undefined) throw new Error("native_otp_input_invalid");
    const body: Record<string, string> = { auth_session: this.capability, operation };
    if (field) body[field] = value!;
    this.capability = null;
    return this.request(body);
  }
  private async request(fields: Record<string, string>): Promise<NativeOtpPrompt | null> {
    this.pending = true;
    try {
      const result = await this.transport(this.endpoint.toString(), { method: "POST",
        headers: { "content-type": "application/x-www-form-urlencoded", accept: "application/json" },
        body: new URLSearchParams(fields).toString(), redirect: "error", credentials: "omit" });
      if (!this.active || !result.ok || result.redirected || result.url !== this.endpoint.toString()) throw new Error("native_otp_unavailable");
      const data = await result.json();
      if (!this.active || !data || typeof data !== "object" || Array.isArray(data)) throw new Error("native_otp_unavailable");
      const record = data as Record<string, unknown>;
      if (Object.keys(record).sort().join(",") === "code,state") {
        if (!["verify", "finish"].includes(fields.operation ?? "") || record.state !== this.state ||
            typeof record.code !== "string" || !record.code || record.code.length > 4096) throw new Error("native_otp_code_invalid");
        this.cancel();
        await this.exchange(record.code);
        return null;
      }
      if (Object.keys(record).sort().join(",") !== "auth_session,message,step" ||
          typeof record.auth_session !== "string" || !capabilityPattern.test(record.auth_session) ||
          record.auth_session === fields.auth_session ||
          typeof record.step !== "string" || !steps.has(record.step) ||
          typeof record.message !== "string" || record.message.length > 500) throw new Error("native_otp_response_invalid");
      this.capability = record.auth_session;
      this.step = record.step as NativeOtpStep;
      return { step: this.step, message: record.message };
    } catch (error) {
      this.cancel();
      throw error;
    } finally { this.pending = false; }
  }
}

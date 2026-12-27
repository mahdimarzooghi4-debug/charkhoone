import { requireOptionalNativeModule } from "expo";
import { Platform } from "react-native";

type SmsCodeEvent = { id: string; code: string };
type SmsRetrieverModule = {
  start(id: string): Promise<boolean>;
  stop(id: string): Promise<void>;
  addListener(name: "onCode", callback: (event: SmsCodeEvent) => void): { remove(): void };
};
const retriever = Platform.OS === "android"
  ? requireOptionalNativeModule<SmsRetrieverModule>("CharkhooneSmsRetriever") : null;

let sequence = 0;
export function newSmsCaptureId() { return `${Date.now()}-${++sequence}`; }
export function subscribeSmsCode(callback: (event: SmsCodeEvent) => void) {
  return retriever?.addListener("onCode", callback);
}
export async function stopSmsCapture(id: string) {
  try { await retriever?.stop(id); } catch { /* manual code entry remains available */ }
}
export async function startSmsCapture(id: string) {
  if (!retriever) return false;
  let timer: ReturnType<typeof setTimeout> | undefined;
  try {
    const ready = await Promise.race([
      retriever.start(id),
      new Promise<false>(resolve => { timer = setTimeout(() => resolve(false), 3500); }),
    ]);
    if (!ready) void stopSmsCapture(id);
    return ready;
  } catch {
    void stopSmsCapture(id); return false;
  } finally { if (timer !== undefined) clearTimeout(timer); }
}

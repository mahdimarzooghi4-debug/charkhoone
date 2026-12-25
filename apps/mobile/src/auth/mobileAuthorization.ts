// A callback is only trusted as the validated result of our initiating browser
// session. Never exchange query parameters obtained from Expo Router/deep links.
export type MobileAuthStatus = "loading" | "unauthenticated" | "authenticated" | "config-error";
export type CallbackDestination = "wait" | "home" | "login";

export function callbackDestination(status: MobileAuthStatus, pending: boolean): CallbackDestination {
  if (status === "authenticated") return "home";
  if (pending || status === "loading") return "wait";
  return "login";
}

type BrowserResult = { type: string; params?: Record<string, string> };
export async function completeMobileAuthorization<T>({ result, state, verifier, exchange, persist }: {
  result: BrowserResult;
  state: string;
  verifier?: string;
  exchange: (code: string, verifier: string) => Promise<T>;
  persist: (token: T) => Promise<void>;
}): Promise<"authenticated" | "cancelled" | "invalid"> {
  if (result.type === "error") return "invalid";
  if (result.type !== "success") return "cancelled";
  const code = result.params?.code;
  if (!state || !verifier || !code || result.params?.state !== state) return "invalid";
  const token = await exchange(code, verifier);
  await persist(token);
  return "authenticated";
}

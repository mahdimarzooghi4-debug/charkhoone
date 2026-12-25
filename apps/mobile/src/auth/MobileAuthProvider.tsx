import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type PropsWithChildren,
} from "react";
import * as AuthSession from "expo-auth-session";
import * as SecureStore from "expo-secure-store";
import * as Crypto from "expo-crypto";
import { fetch as nativeFetch } from "expo/fetch";
import { NativeOtpAttempt, type NativeOtpPrompt, type NativeOtpOperation } from "@/auth/nativeOtp";
import * as WebBrowser from "expo-web-browser";
import {
  MobileRuntimeConfigError,
  readMobileRuntimeConfig,
  type MobileRuntimeConfig,
} from "@/auth/runtimeConfig";

import { completeMobileAuthorization } from "@/auth/mobileAuthorization";
import { isSignedOutRecord, pendingMobileRevocation, revokeMobileRefreshToken, isTerminalRefreshError, type PendingMobileRevocation } from "@/auth/offlineSession";

WebBrowser.maybeCompleteAuthSession();

const TOKEN_STORAGE_KEY = "charkhoone.oidc.token";
const TOKEN_STORAGE_OPTIONS: SecureStore.SecureStoreOptions = {
  keychainAccessible: SecureStore.WHEN_UNLOCKED_THIS_DEVICE_ONLY,
};

type AuthStatus = "loading" | "unauthenticated" | "authenticated" | "config-error";
type StoredToken = AuthSession.TokenResponseConfig;

type MobileAuthContextValue = {
  status: AuthStatus;
  error: string | null;
  signInPending: boolean;
  signIn: () => Promise<void>;
  nativeOtpEnabled: boolean;
  nativeStart: () => Promise<NativeOtpPrompt | null>;
  nativeAdvance: (operation: NativeOtpOperation, value?: string) => Promise<NativeOtpPrompt | null>;
  nativeCancel: () => void;
  signOut: () => Promise<void>;
  apiRequest: <T>(path: string, init?: RequestInit) => Promise<T>;
};

const MobileAuthContext = createContext<MobileAuthContextValue | null>(null);

function loadRuntimeConfig(): { config: MobileRuntimeConfig | null; error: string | null } {
  try {
    return { config: readMobileRuntimeConfig(), error: null };
  } catch (error) {
    const message =
      error instanceof MobileRuntimeConfigError
        ? `${error.code}: ${error.message}`
        : "mobile_runtime_config_unexpected_error";
    return { config: null, error: message };
  }
}

function isStoredToken(value: unknown): value is StoredToken {
  if (!value || typeof value !== "object") return false;
  const token = value as Partial<StoredToken>;
  return (
    typeof token.accessToken === "string" &&
    token.accessToken.length > 0 &&
    typeof token.issuedAt === "number"
  );
}

export function MobileAuthProvider({ children }: PropsWithChildren) {
  const runtime = useMemo(loadRuntimeConfig, []);
  const config = runtime.config;
  const redirectUri = useMemo(
    () => AuthSession.makeRedirectUri({ scheme: "charkhoone", path: "auth/callback" }),
    [],
  );
  const [discovery, setDiscovery] = useState<AuthSession.DiscoveryDocument | null>(null);
  const tokenRef = useRef<StoredToken | null>(null);
  const refreshInFlight = useRef<Promise<string> | null>(null);
  const forceRefresh = useRef(false);
  const closing = useRef(false);
  const pendingRevocation = useRef<PendingMobileRevocation | null>(null);
  const revokeInFlight = useRef<Promise<boolean> | null>(null);
  const [revocationPending, setRevocationPending] = useState(false);
  const [status, setStatus] = useState<AuthStatus>(
    runtime.error ? "config-error" : "loading",
  );
  const [error, setError] = useState<string | null>(runtime.error);
  const [signInPending, setSignInPending] = useState(false);
  const signInInFlight = useRef(false);
  const nativeAttempt = useRef<NativeOtpAttempt | null>(null);

  useEffect(() => {
    if (!config) return;

    let active = true;
    AuthSession.resolveDiscoveryAsync(config.oidcIssuer.toString())
      .then((document) => {
        if (active) setDiscovery(document);
      })
      .catch(() => {
        if (!active) return;
        setError("mobile_oidc_discovery_failed");
        setStatus("config-error");
      });

    return () => {
      active = false;
    };
  }, [config]);

  const authRequestConfig = useMemo<AuthSession.AuthRequestConfig>(() => {
    const extraParams: Record<string, string> = {};
    if (config?.oidcAudience) {
      extraParams.audience = config.oidcAudience;
    }

    return {
      clientId: config?.oidcClientId ?? "unconfigured",
      redirectUri,
      responseType: AuthSession.ResponseType.Code,
      scopes: ["openid", "profile", "offline_access"],
      usePKCE: true,
      extraParams,
    };
  }, [config, redirectUri]);

  const persistToken = useCallback(async (next: AuthSession.TokenResponse) => {
    const serialized = next.getRequestConfig();
    await SecureStore.setItemAsync(
      TOKEN_STORAGE_KEY,
      JSON.stringify(serialized),
      TOKEN_STORAGE_OPTIONS,
    );
    tokenRef.current = serialized;
    forceRefresh.current = false;
    setError(null);
    setStatus("authenticated");
  }, []);

  const clearToken = useCallback(async () => {
    await SecureStore.deleteItemAsync(TOKEN_STORAGE_KEY, TOKEN_STORAGE_OPTIONS);
    tokenRef.current = null;
    forceRefresh.current = false;
    setStatus(config ? "unauthenticated" : "config-error");
  }, [config]);

  useEffect(() => {
    if (!config || runtime.error) return;

    let active = true;
    (async () => {
      try {
        if (!(await SecureStore.isAvailableAsync())) {
          throw new Error("secure_store_unavailable");
        }

        const raw = await SecureStore.getItemAsync(TOKEN_STORAGE_KEY, TOKEN_STORAGE_OPTIONS);
        if (!active) return;

        if (!raw) {
          setStatus("unauthenticated");
          return;
        }

        const parsed: unknown = JSON.parse(raw);
        if (isSignedOutRecord(parsed)) {
          pendingRevocation.current = parsed;
          setRevocationPending(true);
          setError("mobile_logout_pending");
          setStatus("unauthenticated");
          return;
        }
        if (!isStoredToken(parsed)) {
          await SecureStore.deleteItemAsync(TOKEN_STORAGE_KEY, TOKEN_STORAGE_OPTIONS);
          if (active) setStatus("unauthenticated");
          return;
        }

        const restored = new AuthSession.TokenResponse(parsed);
        if (AuthSession.TokenResponse.isTokenFresh(restored) || parsed.refreshToken) {
          tokenRef.current = restored.getRequestConfig();
          setStatus("authenticated");
        } else {
          await SecureStore.deleteItemAsync(TOKEN_STORAGE_KEY, TOKEN_STORAGE_OPTIONS);
          setStatus("unauthenticated");
        }
      } catch {
        if (!active) return;
        setError("mobile_secure_session_restore_failed");
        setStatus("unauthenticated");
      }
    })();

    return () => {
      active = false;
    };
  }, [config, runtime.error]);

  const flushPendingRevocation = useCallback(async (): Promise<boolean> => {
    const record = pendingRevocation.current;
    if (!record) return true;
    if (!config || !discovery) return false;
    if (revokeInFlight.current) return revokeInFlight.current;
    const work = (async () => {
      const verified = await revokeMobileRefreshToken(record, config.oidcIssuer.toString(), config.oidcClientId, discovery.revocationEndpoint);
      if (!verified || pendingRevocation.current !== record) return false;
      try {
        await SecureStore.deleteItemAsync(TOKEN_STORAGE_KEY, TOKEN_STORAGE_OPTIONS);
      } catch { return false; }
      pendingRevocation.current = null;
      setRevocationPending(false);
      setError(previous => previous === "mobile_logout_pending" ? null : previous);
      return true;
    })();
    revokeInFlight.current = work;
    try { return await work; } finally { revokeInFlight.current = null; }
  }, [config, discovery]);

  // Retry a signed-out pending revocation after a cold start when discovery is
  // available. It cannot restore an active session or trigger a new OTP.
  useEffect(() => {
    if (revocationPending && discovery) void flushPendingRevocation();
  }, [revocationPending, discovery, flushPendingRevocation]);

  // Keep the initiating AuthRequest and its PKCE verifier bound to the single
  // native browser session. The router's callback page never reads URL params.
  const signIn = useCallback(async () => {
    if (!config || config.nativeOtpEnabled || !discovery) {
      setError("mobile_oidc_not_ready");
      return;
    }
    if (signInInFlight.current || closing.current) return;
    signInInFlight.current = true;
    setSignInPending(true);
    setError(null);
    try {
      if (!(await flushPendingRevocation())) {
        setError("mobile_logout_pending");
        return;
      }
      // Each login attempt has a fresh state and PKCE verifier.
      const request = new AuthSession.AuthRequest(authRequestConfig);
      const result = await request.promptAsync(discovery, { toolbarColor: "#0D3B36", showTitle: false, enableDefaultShareMenuItem: false });
      if (result.type === "success") setStatus("loading");
      const outcome = await completeMobileAuthorization({
        result,
        state: request.state,
        verifier: request.codeVerifier,
        exchange: (code, verifier) => AuthSession.exchangeCodeAsync({
          clientId: config.oidcClientId,
          code,
          redirectUri,
          scopes: ["openid", "profile", "offline_access"],
          extraParams: { code_verifier: verifier },
        }, discovery),
        persist: persistToken,
      });
      if (outcome !== "authenticated") {
        setStatus("unauthenticated");
        if (outcome !== "cancelled") setError("mobile_oidc_authorization_failed");
      }
    } catch {
      setError("mobile_oidc_code_exchange_failed");
      setStatus("unauthenticated");
    } finally {
      signInInFlight.current = false;
      setSignInPending(false);
    }
  }, [authRequestConfig, config, discovery, flushPendingRevocation, persistToken, redirectUri]);

  const nativeCancel = useCallback(() => {
    nativeAttempt.current?.cancel();
    nativeAttempt.current = null;
  }, []);
  const nativeStart = useCallback(async (): Promise<NativeOtpPrompt | null> => {
    if (!config?.nativeOtpEnabled || config.oidcClientId !== "charkhoone-mobile" || !discovery ||
        signInInFlight.current || closing.current || status !== "unauthenticated") throw new Error("native_otp_unavailable");
    const expectedTokenEndpoint = config.oidcIssuer.toString().replace(/\/$/, "") + "/protocol/openid-connect/token";
    if (discovery.tokenEndpoint !== expectedTokenEndpoint) throw new Error("native_otp_issuer_invalid");
    nativeCancel();
    signInInFlight.current = true;
    setSignInPending(true);
    setError(null);
    try {
      if (!(await flushPendingRevocation())) throw new Error("mobile_logout_pending");
      // 32 random bytes, canonical base64url without padding. Hex would
      // exceed the 43-character S256 challenge but is valid for the verifier.
      const randomHex = async () => Array.from(await Crypto.getRandomBytesAsync(32), b => b.toString(16).padStart(2, "0")).join("");
      const verifier = await randomHex();
      const challenge = (await Crypto.digestStringAsync(Crypto.CryptoDigestAlgorithm.SHA256, verifier,
        { encoding: Crypto.CryptoEncoding.BASE64 })).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
      const state = (await Crypto.digestStringAsync(Crypto.CryptoDigestAlgorithm.SHA256, await randomHex(),
        { encoding: Crypto.CryptoEncoding.BASE64 })).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
      const attempt = new NativeOtpAttempt(config.oidcIssuer, state, challenge, nativeFetch, async code => {
        const token = await AuthSession.exchangeCodeAsync({
          clientId: config.oidcClientId, code, redirectUri: "charkhoone://auth/callback",
          scopes: ["openid", "profile", "offline_access"], extraParams: { code_verifier: verifier },
        }, discovery);
        if (nativeAttempt.current !== attempt || !token.accessToken || !token.refreshToken) throw new Error("native_otp_session_invalid");
        await persistToken(token);
      });
      nativeAttempt.current = attempt;
      return await attempt.start();
    } catch (e) { nativeCancel(); throw e; }
    finally { signInInFlight.current = false; setSignInPending(false); }
  }, [config, discovery, flushPendingRevocation, nativeCancel, persistToken, status]);
  const nativeAdvance = useCallback(async (operation: NativeOtpOperation, value?: string): Promise<NativeOtpPrompt | null> => {
    const attempt = nativeAttempt.current;
    if (!attempt || signInInFlight.current || closing.current) throw new Error("native_otp_unavailable");
    signInInFlight.current = true; setSignInPending(true);
    try {
      const result = await attempt.advance(operation, value);
      if (result === null) nativeCancel();
      return result;
    } catch (e) { nativeCancel(); throw e; }
    finally { signInInFlight.current = false; setSignInPending(false); }
  }, [nativeCancel]);

  const signOut = useCallback(async () => {
    if (closing.current || signInInFlight.current) throw new Error("mobile_logout_busy");
    closing.current = true;
    setError(null);
    const original = tokenRef.current;
    try {
      if (pendingRevocation.current) {
        if (!(await flushPendingRevocation())) setError("mobile_logout_pending");
        return;
      }
      // A rotating refresh token must finish before the logout record names it.
      // New refreshes and API requests are blocked by closing.current.
      if (refreshInFlight.current) await refreshInFlight.current.catch(() => undefined);
      const current = tokenRef.current ?? original;
      if (current?.refreshToken && config) {
        const record = pendingMobileRevocation(config.oidcIssuer.toString(), config.oidcClientId, current.refreshToken);
        // One atomic SecureStore replacement: no active token remains on disk.
        await SecureStore.setItemAsync(TOKEN_STORAGE_KEY, JSON.stringify(record), TOKEN_STORAGE_OPTIONS);
        pendingRevocation.current = record;
        tokenRef.current = null;
        forceRefresh.current = false;
        setRevocationPending(true);
        setStatus("unauthenticated");
        if (!(await flushPendingRevocation())) setError("mobile_logout_pending");
      } else {
        await clearToken();
      }
    } catch (error) {
      setError("mobile_logout_failed");
      throw error;
    } finally { closing.current = false; }
  }, [clearToken, config, flushPendingRevocation]);

  const getFreshAccessToken = useCallback(async () => {
    const token = tokenRef.current;
    if (!config || !token || closing.current || pendingRevocation.current) {
      throw new Error("mobile_authentication_required");
    }
    if (refreshInFlight.current) {
      const access = await refreshInFlight.current;
      if (closing.current || !tokenRef.current) throw new Error("mobile_authentication_required");
      return access;
    }
    const current = new AuthSession.TokenResponse(token);
    if (!forceRefresh.current && AuthSession.TokenResponse.isTokenFresh(current)) return current.accessToken;
    // Connectivity and discovery delays must never discard the offline token.
    if (!token.refreshToken) {
      await clearToken();
      throw new Error("mobile_session_expired");
    }
    if (!discovery) throw new Error("mobile_oidc_not_ready");
    const work = (async () => {
      try {
        const refreshed = await current.refreshAsync({
          clientId: config.oidcClientId,
          scopes: ["openid", "profile", "offline_access"],
        }, discovery);
        await persistToken(refreshed);
        return refreshed.accessToken;
      } catch (error) {
        // Only an authoritative invalid/revoked refresh credential ends the
        // session; transient network or issuer errors keep secure storage intact.
        if (isTerminalRefreshError(error) && !closing.current) await clearToken();
        throw new Error("mobile_session_refresh_failed");
      }
    })();
    refreshInFlight.current = work;
    try {
      const access = await work;
      if (closing.current || !tokenRef.current) throw new Error("mobile_authentication_required");
      return access;
    } finally { if (refreshInFlight.current === work) refreshInFlight.current = null; }
  }, [clearToken, config, discovery, persistToken]);

  const apiRequest = useCallback(
    async <T,>(path: string, init: RequestInit = {}): Promise<T> => {
      if (!config || !path.startsWith("/api/v1/")) {
        throw new Error("mobile_api_path_invalid");
      }

      const accessToken = await getFreshAccessToken();
      const target = new URL(path, config.apiBaseUrl);
      if (target.origin !== config.apiBaseUrl.origin) {
        throw new Error("mobile_api_origin_invalid");
      }

      const headers = new Headers(init.headers);
      headers.set("authorization", `Bearer ${accessToken}`);
      headers.set("accept", "application/json");

      const result = await fetch(target.toString(), {
        ...init,
        headers,
        redirect: "error",
      });

      if (result.status === 401) {
        if (tokenRef.current?.accessToken === accessToken) forceRefresh.current = true;
        throw new Error("mobile_authentication_required");
      }

      if (!result.ok) {
        let code = "mobile_api_request_failed";
        try {
          const problem = (await result.json()) as { code?: string };
          if (problem.code) code = problem.code;
        } catch {
          // Keep the generic code when the API body is not JSON.
        }
        throw new Error(`${code}:${result.status}`);
      }

      if (result.status === 204) return undefined as T;
      return (await result.json()) as T;
    },
    [config, getFreshAccessToken],
  );

  const value = useMemo<MobileAuthContextValue>(
    () => ({ status, error, signInPending, signIn, signOut, apiRequest, nativeOtpEnabled: config?.nativeOtpEnabled === true, nativeStart, nativeAdvance, nativeCancel }),
    [apiRequest, error, signInPending, signIn, signOut, status, config?.nativeOtpEnabled, nativeStart, nativeAdvance, nativeCancel],
  );

  return <MobileAuthContext.Provider value={value}>{children}</MobileAuthContext.Provider>;
}

export function useMobileAuth() {
  const value = useContext(MobileAuthContext);
  if (!value) {
    throw new Error("useMobileAuth must be used inside MobileAuthProvider.");
  }
  return value;
}

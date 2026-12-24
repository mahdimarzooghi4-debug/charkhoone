/** Customer gateway/API boundary: no browser fallback credentials, no token logging. */
export type CustomerApiOutcome =
  | { kind: "disabled" | "missing_token" | "malformed_token" | "invalid_base" | "network_error" }
  | { kind: "http"; response: Response };

export async function requestCustomerApi(input: {
  enabled: boolean; forwardedToken: string | null; baseUrl: string;
  path: string; method?: string; body?: unknown;
}, fetcher: typeof fetch = fetch): Promise<CustomerApiOutcome> {
  if (!input.enabled) return { kind: "disabled" };
  const token = input.forwardedToken?.trim();
  if (!token) return { kind: "missing_token" };
  // No Authorization, cookie, query parameter or client-provided fallback.
  if (!/^[A-Za-z0-9._~-]+$/.test(token)) return { kind: "malformed_token" };
  let base: URL;
  try {
    base = new URL(input.baseUrl);
    if (!["http:", "https:"].includes(base.protocol) || base.username || base.password ||
        base.pathname !== "/" || base.search || base.hash ||
        !input.path.startsWith("/api/v1/") || input.path.includes("\\") ||
        new URL(input.path, base).origin !== base.origin ||
        !new URL(input.path, base).pathname.startsWith("/api/v1/")) return { kind: "invalid_base" };
  } catch { return { kind: "invalid_base" }; }
  try {
    return { kind: "http", response: await fetcher(new URL(input.path, base), {
      method: input.method ?? "GET", headers: {
        authorization: `Bearer ${token}`, accept: "application/json",
        ...(input.body === undefined ? {} : { "content-type": "application/json" }),
      }, body: input.body === undefined ? undefined : JSON.stringify(input.body),
      cache: "no-store", redirect: "error", signal: AbortSignal.timeout(10000),
    }) };
  } catch { return { kind: "network_error" }; }
}

export type BootstrapState = "ready" | "activation_required" | "unauthorized" |
  "forbidden" | "invalid_response" | "unavailable" | "missing_token" |
  "malformed_token" | "disabled" | "invalid_base" | "network_error";

export function bootstrapState(outcome: CustomerApiOutcome, payload: unknown, dashboardValid: boolean): BootstrapState {
  if (outcome.kind !== "http") return outcome.kind;
  const status = outcome.response.status;
  if (status === 401) return "unauthorized";
  if (status === 403) {
    return payload !== null && typeof payload === "object" && "code" in payload &&
      payload.code === "local_user_not_found" ? "activation_required" : "forbidden";
  }
  if (status >= 200 && status < 300) return dashboardValid ? "ready" : "invalid_response";
  return "unavailable";
}

export function bootstrapDiagnostic(outcome: CustomerApiOutcome, state: BootstrapState) {
  // Only fixed enums, status number, and an API-generated trace ID. Never
  // serialize any header/request/response object, payload, token, or exception.
  const trace = outcome.kind === "http" ? outcome.response.headers.get("x-trace-id") : null;
  return { event: "customer-bootstrap", result: state,
    forwarded: outcome.kind === "http" || outcome.kind === "network_error" || outcome.kind === "invalid_base" || outcome.kind === "malformed_token",
    attempted: outcome.kind === "http" || outcome.kind === "network_error",
    status: outcome.kind === "http" ? outcome.response.status : null,
    trace: trace && /^[a-f0-9]{32}$/i.test(trace) ? trace : null };
}

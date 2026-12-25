// A signed-out record is deliberately distinct from an active TokenResponse.
// Store it in SecureStore under the same key before clearing the active session.
// A killed/restarted app can retry server revocation but cannot use this token
// to regain authenticated status.
export type PendingMobileRevocation = {
  kind: "signed-out-pending-revocation";
  issuer: string;
  clientId: string;
  refreshToken: string;
};

export function pendingMobileRevocation(issuer: string, clientId: string, refreshToken: string): PendingMobileRevocation {
  if (!issuer || !clientId || !refreshToken) throw new Error("mobile_revocation_record_invalid");
  return { kind: "signed-out-pending-revocation", issuer, clientId, refreshToken };
}

export function isSignedOutRecord(value: unknown): value is PendingMobileRevocation {
  return !!value && typeof value === "object" && (value as Partial<PendingMobileRevocation>).kind === "signed-out-pending-revocation";
}

export async function revokeMobileRefreshToken(record: PendingMobileRevocation, issuer: string, clientId: string,
  endpoint: string | undefined, request: typeof fetch = fetch): Promise<boolean> {
  if (record.issuer !== issuer || record.clientId !== clientId || typeof record.refreshToken !== "string" || !record.refreshToken) return false;
  if (endpoint !== `${issuer.replace(/\/$/, "")}/protocol/openid-connect/revoke`) return false;
  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), 8000);
  try {
    const response = await request(endpoint, {
      method: "POST",
      headers: { "content-type": "application/x-www-form-urlencoded", "accept": "application/json" },
      body: new URLSearchParams({ client_id: clientId, token: record.refreshToken, token_type_hint: "refresh_token" }).toString(),
      redirect: "error", signal: controller.signal,
    });
    return response.ok;
  } catch { return false; }
  finally { clearTimeout(timeout); }
}

export function isTerminalRefreshError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const code = (error as { code?: string }).code;
  return code === "invalid_grant" || code === "invalid_token";
}

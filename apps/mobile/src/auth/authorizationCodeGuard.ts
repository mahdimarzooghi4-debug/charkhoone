/**
 * Validate the native OIDC authorization-code callback before token exchange.
 * The PKCE verifier alone is not a substitute for binding the response to
 * the app's initiated authorization request (OAuth state / CSRF protection).
 */
export function validateMobileAuthorizationCallback(
  response: { code?: string; state?: string },
  request: { state?: string; codeVerifier?: string },
): string | null {
  if (
    !request.state ||
    !response.state ||
    response.state !== request.state
  ) {
    return "mobile_oidc_state_mismatch";
  }

  if (!response.code || !request.codeVerifier) {
    return "mobile_oidc_code_exchange_invalid";
  }

  return null;
}

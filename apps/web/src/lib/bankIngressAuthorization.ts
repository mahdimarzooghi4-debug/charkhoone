// Explicit boundary: protected bank routes use only the access-token header
// inserted by the isolated OAuth2 Proxy after Nginx strips incoming headers.
// The API remains responsible for role, subject, bank and exact grant checks.
export function bankIngressAuthorization(kind: "bank" | "organization", ingressEnabled: boolean,
  authorization: string | null, forwarded: string | null): string | null {
  if (kind !== "bank" || !ingressEnabled) return authorization;
  if (!forwarded || forwarded.length > 16384 || !/^[A-Za-z0-9._-]+$/.test(forwarded)) return null;
  return "Bearer " + forwarded;
}

// Historical Figma fixtures are retained solely for local design work. Neither
// a production environment variable nor an incoming request can enable them.
export function mayExposeBankFixture(nodeEnv: string | undefined, flag: string | undefined): boolean {
  return nodeEnv === "development" && flag === "true";
}

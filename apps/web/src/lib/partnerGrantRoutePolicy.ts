// Keep the admin partner grant transport narrowly scoped to the existing API contracts.
const uuid = "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}";
const route = new RegExp(
  "^/api/v1/admin/(banks|organizations)/(" + uuid + ")/manager-nominations/(" + uuid + ")/(read-summary-grant|request-reference-grant|plan-authoring-grant|manual-review-grant|funding-evidence-grant|organization-read-grant|organization-beneficiary-grant|organization-plan-acceptance-grant|organization-payment-evidence-grant)(/revoke)?$", "i",
);
export function isPartnerGrantRoute(target: URL, init: RequestInit): boolean {
  if (target.search || target.hash || init.body != null) return false;
  const match = route.exec(target.pathname);
  if (!match) return false;
  const kind = match[1].toLowerCase(), capability = match[4].toLowerCase();
  if (match[2] === "00000000-0000-0000-0000-000000000000" || match[3] === "00000000-0000-0000-0000-000000000000") return false;
  if ((kind === "organizations") !== (["organization-read-grant","organization-beneficiary-grant","organization-plan-acceptance-grant","organization-payment-evidence-grant"].includes(capability))) return false;
  const method = (init.method ?? "GET").toUpperCase();
  return match[5] ? method === "POST" : method === "GET" || method === "PUT";
}

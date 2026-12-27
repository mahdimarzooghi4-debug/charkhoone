// Keep the admin partner grant transport narrowly scoped to the existing API contracts.
const uuid = "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}";
const route = new RegExp(
  "^/api/v1/admin/(banks|organizations)/(" + uuid + ")/manager-nominations/(" + uuid + ")/(read-summary-grant|request-reference-grant|plan-authoring-grant|manual-review-grant|funding-evidence-grant|organization-read-grant|organization-beneficiary-grant|organization-plan-acceptance-grant|organization-payment-evidence-grant)(/revoke)?$", "i",
);
export function isPartnerGrantRoute(target: URL, init: RequestInit): boolean {
  if (target.search || target.hash) return false;
  const brokerageRoute = new RegExp("^/api/v1/admin/banks/("+uuid+")/brokerage-relationships(?:/("+uuid+")(/revoke)?)?$","i");
  const brokerageMatch=brokerageRoute.exec(target.pathname);
  if(brokerageMatch){
    const zero="00000000-0000-0000-0000-000000000000";
    if(brokerageMatch[1]===zero||brokerageMatch[2]===zero)return false;
    const method=(init.method??"GET").toUpperCase();
    if(!brokerageMatch[2])return method==="GET"&&init.body==null;
    if(brokerageMatch[3])return method==="POST"&&init.body==null;
    if(method!=="PUT"||typeof init.body!=="string"||init.body.length>128||new Headers(init.headers).get("content-type")!=="application/json")return false;
    try{
      const payload:unknown=JSON.parse(init.body);
      if(!payload||typeof payload!=="object"||Array.isArray(payload)||Object.keys(payload).length!==1)return false;
      const id=(payload as Record<string,unknown>).brokerageId;
      return typeof id==="string"&&id!==zero&&new RegExp("^"+uuid+"$","i").test(id)&&JSON.stringify({brokerageId:id})===init.body;
    }catch{return false;}
  }
  if (init.body != null) return false;
  const match = route.exec(target.pathname);
  if (!match) return false;
  const kind = match[1].toLowerCase(), capability = match[4].toLowerCase();
  if (match[2] === "00000000-0000-0000-0000-000000000000" || match[3] === "00000000-0000-0000-0000-000000000000") return false;
  if ((kind === "organizations") !== (["organization-read-grant","organization-beneficiary-grant","organization-plan-acceptance-grant","organization-payment-evidence-grant"].includes(capability))) return false;
  const method = (init.method ?? "GET").toUpperCase();
  return match[5] ? method === "POST" : method === "GET" || method === "PUT";
}

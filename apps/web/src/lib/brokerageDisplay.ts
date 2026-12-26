// Present only existing display values; retain exact identifiers in routes and forms.
export function brokerageDisplayText(value: string, fallback:string):string {
  const trimmed=value.trim();
  if(!trimmed || /[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}/iu.test(trimmed))return fallback;
  return trimmed.replace(/[0-9٠-٩]/gu,d=>"۰۱۲۳۴۵۶۷۸۹"[d.charCodeAt(0)>=0x660?d.charCodeAt(0)-0x660:Number(d)]);
}
export function brokerageNameFromVerifiedAuthorization(authorization:string|null):string|null {
  // For display only; caller has already received a successful manager-scoped API read.
  const match=authorization?.match(/^Bearer [A-Za-z0-9_-]+\.([A-Za-z0-9_-]+)\.[A-Za-z0-9_-]+$/i);
  if(!match||match[1].length>32768)return null;
  try {
    const claims=JSON.parse(Buffer.from(match[1],"base64url").toString("utf8"));
    if(typeof claims!=="object"||claims===null||Array.isArray(claims))return null;
    const valid=(v:unknown)=>typeof v==="string"&&v.trim().length>0&&v.trim().length<=120&&!/[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/u.test(v)&&!/^[+0-9۰-۹٠-٩\s-]+$/u.test(v)?brokerageDisplayText(v,""):null;
    const first=valid(claims.given_name),last=valid(claims.family_name);
    return first&&last?first+" "+last:valid(claims.name)||null;
  }catch{return null;}
}

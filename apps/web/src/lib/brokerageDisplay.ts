// Present only existing display values; retain exact identifiers in routes and forms.
export function brokerageDisplayText(value: string, fallback:string):string {
  const trimmed=value.trim();
  if(!trimmed || /[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}/iu.test(trimmed))return fallback;
  return trimmed.replace(/[0-9٠-٩]/gu,d=>"۰۱۲۳۴۵۶۷۸۹"[d.charCodeAt(0)>=0x660?d.charCodeAt(0)-0x660:Number(d)]);
}
export function brokerageHumanName(value:unknown):string|null {
  if(typeof value!=="string")return null;
  const clean=value.trim().replace(/ +/g," ").normalize("NFC");
  return clean.length>0&&clean.length<=120&&!/\b(?:[a-f0-9]{32}|[a-f0-9]{64})\b/i.test(clean)&&/^\p{L}[\p{L}\p{M} '’\u200c-]*$/u.test(clean)?clean:null;
}
export function identifyBrokerageStaff<T extends {userId:string;name:string|null;role:string|null}>(rows:readonly T[],userId:string):T|null {
  const found=rows.filter(row=>row.userId===userId);
  if(found.length!==1||found[0].role==="manager")return null;
  const name=brokerageHumanName(found[0].name);
  if(!name)return null;
  const key=(value:unknown)=>brokerageHumanName(value)?.normalize("NFKC").replace(/ي/g,"ی").replace(/ك/g,"ک").replace(/\u200c/g,"").toLocaleLowerCase("fa-IR");
  return rows.filter(row=>key(row.name)===key(name)).length===1?found[0]:null;
}
export function brokerageNameFromVerifiedAuthorization(authorization:string|null):string|null {
  // For display only; caller has already received a successful manager-scoped API read.
  const match=authorization?.match(/^Bearer [A-Za-z0-9_-]+\.([A-Za-z0-9_-]+)\.[A-Za-z0-9_-]+$/i);
  if(!match||match[1].length>32768)return null;
  try {
    const claims=JSON.parse(Buffer.from(match[1],"base64url").toString("utf8"));
    if(typeof claims!=="object"||claims===null||Array.isArray(claims))return null;
    const valid=brokerageHumanName;
    const first=valid(claims.given_name),last=valid(claims.family_name);
    return first&&last?first+" "+last:valid(claims.name)||null;
  }catch{return null;}
}

export function brokerageIdentityText(value:string,fallback:string):string{
 if(/[@\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/u.test(value)||/(?:[+۰-۹٠-٩0-9][\s-]*){10,}/u.test(value))return fallback;
 return brokerageDisplayText(value.replace(/\b(?:[0-9a-f]{32}|[0-9a-f]{64})\b/gi,""),fallback);
}

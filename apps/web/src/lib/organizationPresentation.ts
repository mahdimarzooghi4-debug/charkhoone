/** Presentation only. Never change canonical identifiers, URL parameters, or API values. */
export function faDisplay(value:string):string {
  return value.replace(/[0-9]/g, digit=>"۰۱۲۳۴۵۶۷۸۹"[Number(digit)]).replace(/[٠-٩]/g,digit=>"۰۱۲۳۴۵۶۷۸۹"[digit.charCodeAt(0)-0x660]);
}
export function planVersionDisplay(version:string):string {
  const clean=version.trim();
  if(/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(clean))return "—";
  return faDisplay(clean.replace(/^v(?=\d)/i,""));
}
/**
 * For display only after an exact authorized organization read succeeds for
 * this same forwarded access token. The API remains the sole authority.
 * Do not use username, subject, phone, email or role claims as a display name.
 */
export function organizationManagerDisplayName(authorization:string|null):string|null {
  const match=authorization?.match(/^Bearer [A-Za-z0-9_-]+\.([A-Za-z0-9_-]+)\.[A-Za-z0-9_-]+$/i);
  if(!match||match[1].length>32768)return null;
  try {
    const claims:unknown=JSON.parse(Buffer.from(match[1],"base64url").toString("utf8"));
    if(typeof claims!=="object"||claims===null||Array.isArray(claims))return null;
    const c=claims as Record<string,unknown>;
    const clean=(v:unknown):string|null=>{
      if(typeof v!=="string")return null;
      const s=v.trim().replace(/\s+/gu," ");
      return s.length&&s.length<=120&&!/[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069@]/u.test(s)&&!/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(s)&&!/^\+?[0-9۰-۹٠-٩\s-]+$/u.test(s)?faDisplay(s):null;
    };
    const first=clean(c.given_name),last=clean(c.family_name);
    return first&&last?first+" "+last:clean(c.name);
  }catch{return null;}
}

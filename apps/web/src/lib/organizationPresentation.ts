/** Presentation only. Never change canonical identifiers, URL parameters, or API values. */
export function faDisplay(value:string):string {
  return value.replace(/[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/gu,"").replace(/\b(?:[0-9a-f]{32}|[0-9a-f]{64})\b/gi,"").replace(/[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}/gi,"").trim().replace(/[0-9]/g, digit=>"۰۱۲۳۴۵۶۷۸۹"[Number(digit)]).replace(/[٠-٩]/g,digit=>"۰۱۲۳۴۵۶۷۸۹"[digit.charCodeAt(0)-0x660]) || "—";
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
      const s=v.trim().replace(/ +/g," ").normalize("NFC");
      return s.length&&s.length<=120&&!/\b(?:[a-f0-9]{32}|[a-f0-9]{64})\b/i.test(s)&&/^\p{L}[\p{L}\p{M} '’\u200c-]*$/u.test(s)?s:null;
    };
    const first=clean(c.given_name),last=clean(c.family_name);
    return first&&last?first+" "+last:clean(c.name);
  }catch{return null;}
}

export function organizationIdentityName(value:string):string{
 if(/[@\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/u.test(value)||/(?:[+۰-۹٠-٩0-9][\s-]*){10,}/u.test(value))return "سازمان";
 const result=faDisplay(value);return result==="—"?"سازمان":result;
}

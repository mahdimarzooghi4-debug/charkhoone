/** Presentation only; never modify optimistic values, request IDs, or route keys. */
export function bankDisplay(value:string):string {
 return value.replace(/[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/gu,"").replace(/\b(?:[0-9a-f]{32}|[0-9a-f]{64})\b/gi,"").replace(/[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}/gi,"").trim().replace(/[0-9]/g,d=>"۰۱۲۳۴۵۶۷۸۹"[Number(d)]).replace(/[٠-٩]/g,d=>"۰۱۲۳۴۵۶۷۸۹"[d.charCodeAt(0)-0x660]) || "—";
}
export function bankHumanName(value:string|null):string|null {
 if(!value)return null;
 const clean=value.trim().replace(/ +/g," ").normalize("NFC");
 return clean.length>0&&clean.length<=120&&!/\b(?:[a-f0-9]{32}|[a-f0-9]{64})\b/i.test(clean)&&/^\p{L}[\p{L}\p{M} '’\u200c-]*$/u.test(clean)?clean:null;
}

/** Identity labels never render contact details or opaque identifiers. */
export function bankIdentityName(value:string):string {
 if(/[@\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/u.test(value)||/(?:[+۰-۹٠-٩0-9][\s-]*){10,}/u.test(value))return "بانک";
 const result=bankDisplay(value);
 return result==="—"?"بانک":result;
}

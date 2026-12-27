// Only customer-owned consent responses are accepted. No raw phone/national IDs.
const isRecord=(x:unknown):x is Record<string,unknown>=>x!==null&&typeof x==="object"&&!Array.isArray(x);
export const consentId=(x:unknown):x is string=>typeof x==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(x)&&x!=="00000000-0000-0000-0000-000000000000";
const code=(x:unknown):x is number=>typeof x==="number"&&Number.isInteger(x)&&x>0&&x<=2147483647;
const name=(x:unknown):x is string=>typeof x==="string"&&x.trim().length>0&&x.length<=200;
export function normalizeOrganizationCode(x:unknown):number|null{
 if(typeof x!=="string"||x.length>16)return null;
 const n=x.trim().replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660));
 if(!/^[1-9][0-9]{0,9}$/.test(n))return null;
 const value=Number(n);return code(value)?value:null;
}
export type LinkPreview={organizationId:string;organizationName:string;organizationCode:number};
export function parseLinkPreview(x:unknown,expectedCode?:number):LinkPreview|null{
 if(!isRecord(x)||!consentId(x.organizationId)||!name(x.organizationName)||!code(x.organizationCode)||
    (expectedCode!==undefined&&x.organizationCode!==expectedCode)||Object.keys(x).some(k=>!["organizationId","organizationName","organizationCode"].includes(k)))return null;
 return {organizationId:x.organizationId,organizationName:x.organizationName,organizationCode:x.organizationCode};
}
export type AccountLink=LinkPreview&{id:string;current:boolean;consentedAtUtc:string};
export function parseAccountLinks(x:unknown):AccountLink[]|null{
 if(!isRecord(x)||!Array.isArray(x.items)||x.items.length>1000||Object.keys(x).some(k=>k!=="items"))return null;
 const result:AccountLink[]=[],seen=new Set<string>();
 for(const v of x.items){
  if(!isRecord(v)||!consentId(v.id)||seen.has(v.id)||!consentId(v.organizationId)||!name(v.organizationName)||!code(v.organizationCode)||
      typeof v.current!=="boolean"||typeof v.consentedAtUtc!=="string"||!Number.isFinite(Date.parse(v.consentedAtUtc))||
      Object.keys(v).some(k=>!["id","organizationId","organizationName","organizationCode","current","consentedAtUtc"].includes(k)))return null;
  seen.add(v.id);result.push({id:v.id,organizationId:v.organizationId,organizationName:v.organizationName,organizationCode:v.organizationCode,current:v.current,consentedAtUtc:v.consentedAtUtc});
 }
 return result;
}

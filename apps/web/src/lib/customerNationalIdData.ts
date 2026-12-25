export type CustomerNationalIdProfile={saved:boolean;nationalIdMasked:string|null;verified:boolean;canSave:boolean};
export function normalizeCustomerNationalId(input:unknown):string|null {
 if(typeof input!=="string")return null;
 const value=input.trim().replace(/[۰-۹٠-٩]/g,digit=>String(digit.charCodeAt(0)>=0x6f0?digit.charCodeAt(0)-0x6f0:digit.charCodeAt(0)-0x660));
 if(!/^[0-9]{10}$/.test(value)||[...value].every(d=>d===value[0]))return null;
 const sum=[...value.slice(0,9)].reduce((total,digit,index)=>total+Number(digit)*(10-index),0),remainder=sum%11;
 return Number(value[9])===(remainder<2?remainder:11-remainder)?value:null;
}
export function parseCustomerNationalId(input:unknown):CustomerNationalIdProfile|null {
 if(!input||typeof input!=="object")return null;const row=input as Record<string,unknown>;
 if(typeof row.saved!=="boolean"||typeof row.verified!=="boolean"||typeof row.canSave!=="boolean"||
 (row.saved&&(typeof row.nationalIdMasked!=="string"||!/^••••••[0-9]{4}$/.test(row.nationalIdMasked)))||
 (!row.saved&&(row.verified||row.nationalIdMasked!==null)))return null;
 return {saved:row.saved,nationalIdMasked:row.nationalIdMasked as string|null,verified:row.verified,canSave:row.canSave};
}
export function customerAvatarDataUrl(value:unknown):string|null {
 return typeof value==="string"&&value.length<=720000&&/^data:image\/(?:jpeg|png|webp);base64,[A-Za-z0-9+/]+={0,2}$/.test(value)?value:null;
}

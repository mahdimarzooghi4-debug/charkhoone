// Self-declared profile value. No local persistence and no provider inference.
export type CustomerNationalIdProfile = { saved: boolean; nationalIdMasked: string | null; verified: boolean; canSave: boolean };
export function normalizeNationalId(input: string): string | null {
  const value = input.trim().replace(/[۰-۹٠-٩]/g, digit => String(digit.charCodeAt(0) >= 0x6f0 ? digit.charCodeAt(0)-0x6f0 : digit.charCodeAt(0)-0x660));
  if (!/^[0-9]{10}$/.test(value) || [...value].every(digit=>digit===value[0])) return null;
  const sum=[...value.slice(0,9)].reduce((total,digit,index)=>total+Number(digit)*(10-index),0), remainder=sum%11;
  return Number(value[9])===(remainder<2?remainder:11-remainder)?value:null;
}
export function parseCustomerNationalId(value: unknown): CustomerNationalIdProfile {
  if (typeof value!=="object" || value===null) throw new Error("invalid_profile_national_id_response");
  const row=value as Record<string,unknown>;
  if (typeof row.saved!=="boolean" || typeof row.verified!=="boolean" || typeof row.canSave!=="boolean" ||
      (row.saved && (typeof row.nationalIdMasked!=="string" || !/^••••••[0-9]{4}$/.test(row.nationalIdMasked))) ||
      (!row.saved && (row.verified || row.nationalIdMasked!==null))) throw new Error("invalid_profile_national_id_response");
  return {saved:row.saved,nationalIdMasked:row.nationalIdMasked as string|null,verified:row.verified,canSave:row.canSave};
}

export type CustomerProperty = {propertyId:string;contractId:string;role:"Tenant"|"Owner";status:string;updatedAtUtc:string};
export type CustomerPropertyPage = {page:number;pageSize:number;hasMore:boolean;items:CustomerProperty[]};
const id=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v)&&!/^(00000000-0000-0000-0000-000000000000)$/.test(v);
const object=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const int=(v:unknown):v is number=>typeof v==="number"&&Number.isSafeInteger(v);
function item(v:unknown):v is CustomerProperty{
 return object(v)&&id(v.propertyId)&&id(v.contractId)&&(v.role==="Owner"||v.role==="Tenant")&&
 typeof v.status==="string"&&v.status.length>0&&v.status.length<=60&&typeof v.updatedAtUtc==="string"&&Number.isFinite(Date.parse(v.updatedAtUtc));
}
export function parseCustomerProperties(v:unknown,expected:number):CustomerPropertyPage|null{
 if(!object(v)||v.page!==expected||!int(v.pageSize)||v.pageSize<1||v.pageSize>25||typeof v.hasMore!=="boolean"||
 !Array.isArray(v.items)||v.items.length>v.pageSize||!v.items.every(item)||(v.hasMore&&v.items.length!==v.pageSize))return null;
 if(new Set(v.items.map(x=>x.propertyId.toLowerCase())).size!==v.items.length)return null;
 return {page:expected,pageSize:v.pageSize,hasMore:v.hasMore,items:v.items};
}

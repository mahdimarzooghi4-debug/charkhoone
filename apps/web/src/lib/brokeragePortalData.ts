export const brokerageId = (v: unknown): v is string => typeof v === "string" && /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/iu.test(v) && v !== "00000000-0000-0000-0000-000000000000";
export type OwnBrokerage = { brokerageId: string; name: string };
export type BrokeragePage<T> = { page: number; hasMore: boolean; items: T[] };
export type BrokerageOverview = OwnBrokerage & { staffCount: number; activeStaffCount: number; activeManagerCount: number; agreementReadAvailable: boolean };
export type BrokerageAgreement = { agreementId: string; contractReference: string; ratePercent: string; startsOn: string; endsOn: string | null };
export type BrokerageAgreementPage = OwnBrokerage & BrokeragePage<BrokerageAgreement>;
const obj = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null && !Array.isArray(v);
const text = (v: unknown, max: number): v is string => typeof v === "string" && v.trim().length > 0 && v.length <= max;
const count = (v: unknown): v is number => typeof v === "number" && Number.isSafeInteger(v) && v >= 0;

export function brokeragePageNumber(value: string | string[] | undefined): number | null {
  if (value === undefined) return 1;
  if (typeof value !== "string" || !/^[1-9]\d{0,4}$/u.test(value) || Number(value) > 10000) return null;
  return Number(value);
}

function own(v: unknown): OwnBrokerage | null {
  return obj(v) && brokerageId(v.brokerageId) && text(v.name, 120) ? {brokerageId:v.brokerageId.toLowerCase(),name:v.name} : null;
}
function parsePage<T>(v: unknown, requested: number, parse: (v: unknown)=>T|null, id: (item:T)=>string): BrokeragePage<T> | null {
  if (!Number.isSafeInteger(requested) || requested < 1 || requested > 10000 || !obj(v) || v.page !== requested ||
      typeof v.hasMore !== "boolean" || !Array.isArray(v.items) || v.items.length > 25 || (v.hasMore && v.items.length !== 25)) return null;
  const items: T[] = [], ids = new Set<string>();
  for (const raw of v.items) {
    const item = parse(raw);
    if (!item || ids.has(id(item))) return null;
    ids.add(id(item)); items.push(item);
  }
  return { page:requested, hasMore:v.hasMore, items };
}
export function parseOwnBrokeragePage(v: unknown, requested: number): BrokeragePage<OwnBrokerage> | null {
  return parsePage(v,requested,own,x=>x.brokerageId);
}
export function parseBrokerageOverview(v: unknown, id: string): BrokerageOverview | null {
  const partner=own(v);
  if (!brokerageId(id) || !partner || partner.brokerageId !== id.toLowerCase() || !obj(v) || !count(v.staffCount) || !count(v.activeStaffCount) || !count(v.activeManagerCount) ||
      v.activeManagerCount < 1 || v.activeManagerCount > v.activeStaffCount || v.activeStaffCount > v.staffCount || typeof v.agreementReadAvailable !== "boolean") return null;
  return { ...partner, staffCount:v.staffCount, activeStaffCount:v.activeStaffCount, activeManagerCount:v.activeManagerCount, agreementReadAvailable:v.agreementReadAvailable };
}
function date(v: unknown): v is string {
  if (typeof v !== "string" || !/^\d{4}-\d{2}-\d{2}$/u.test(v)) return false;
  const d=new Date(v+"T00:00:00Z");
  return Number.isFinite(d.getTime()) && d.toISOString().slice(0,10)===v;
}
function agreement(v: unknown): BrokerageAgreement | null {
  if (!obj(v) || !brokerageId(v.agreementId) || !text(v.contractReference,120) || typeof v.ratePercent!=="string" ||
      !/^\d{1,3}(?:\.\d{1,4})?$/u.test(v.ratePercent) || Number(v.ratePercent)>100 || !date(v.startsOn) ||
      (v.endsOn!==null && (!date(v.endsOn)||v.endsOn<v.startsOn))) return null;
  return {agreementId:v.agreementId.toLowerCase(),contractReference:v.contractReference,ratePercent:v.ratePercent,startsOn:v.startsOn,endsOn:v.endsOn};
}
export function parseBrokerageAgreementPage(v: unknown, id: string, requested: number): BrokerageAgreementPage | null {
  const partner=own(v);
  if (!brokerageId(id)||!partner||partner.brokerageId!==id.toLowerCase()) return null;
  const page=parsePage(v,requested,agreement,x=>x.agreementId);
  return page?{...partner,...page}:null;
}

export type BrokerageEmployee = OwnBrokerage & {role:"viewer"|"operations";agreementReadAvailable?:boolean};
function employee(v:unknown):BrokerageEmployee|null {
  const partner=own(v);
  return partner&&obj(v)&&Object.keys(v).every(k=>["brokerageId","name","role","agreementReadAvailable"].includes(k))&&(v.role==="viewer"||v.role==="operations")&&
    (v.agreementReadAvailable===undefined||typeof v.agreementReadAvailable==="boolean")?{...partner,role:v.role,...(typeof v.agreementReadAvailable==="boolean"?{agreementReadAvailable:v.agreementReadAvailable}:{})}:null;
}
export function parseBrokerageEmployeePage(v:unknown,requested:number):BrokeragePage<BrokerageEmployee>|null{
  return parsePage(v,requested,employee,x=>x.brokerageId);
}
export function parseBrokerageEmployeeOverview(v:unknown,id:string):BrokerageEmployee|null{
  const result=employee(v);return brokerageId(id)&&result?.brokerageId===id.toLowerCase()?result:null;
}

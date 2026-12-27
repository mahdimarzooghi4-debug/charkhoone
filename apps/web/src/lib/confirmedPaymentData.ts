export type ConfirmedPaymentScope="bank"|"organization"|"admin";
const routeKinds={
  TenantContribution:["Tenant","CharKhooneSettlement"],
  TenantMonthly:["Tenant","CharKhooneSettlement"],
  OrganizationShare:["Organization","CharKhooneSettlement"],
  BankFunding:["Bank","Brokerage"],
  OwnerPayout:["CharKhooneSettlement","Owner"],
  BankRemittance:["CharKhooneSettlement","Bank"],
  BrokeragePlacement:["CharKhooneSettlement","Brokerage"],
  BrokerageReturn:["Brokerage","CharKhooneSettlement"],
  BrokerageMonthlyProfitReturn:["Brokerage","CharKhooneSettlement"],
  MembershipFee:["Tenant","CharKhooneRevenue"],
} as const;
export type ConfirmedPaymentPurpose=keyof typeof routeKinds;
export type ConfirmedPartyKind=typeof routeKinds[ConfirmedPaymentPurpose][number];
export type ConfirmedPaymentRow={id:string;caseReference:string|null;contractId:string|null;purpose:ConfirmedPaymentPurpose;sourceKind:ConfirmedPartyKind;destinationKind:ConfirmedPartyKind;amountRial:string;currency:"IRR";confirmedAtUtc:string};
export type ConfirmedPaymentPage={scopeId:string|null;page:number;pageSize:25;hasMore:boolean;items:ConfirmedPaymentRow[]};
export type ConfirmedPaymentReportKind="bank-confirmed-payments"|"organization-confirmed-payments"|"admin-confirmed-payments";
export const confirmedPaymentPurposeLabels:Record<ConfirmedPaymentPurpose,string>={
  TenantContribution:"آورده مستأجر",TenantMonthly:"پرداخت ماهانه مستأجر",OrganizationShare:"سهم سازمان",BankFunding:"تأمین مالی بانک",
  OwnerPayout:"پرداخت مالک",BankRemittance:"پرداخت به بانک",BrokeragePlacement:"واریز به کارگزاری",BrokerageReturn:"بازگشت از کارگزاری",
  BrokerageMonthlyProfitReturn:"واریز سود ماهانه کارگزاری",MembershipFee:"حق عضویت",
};
export const confirmedPartyLabels:Record<ConfirmedPartyKind,string>={Tenant:"مستأجر",Organization:"سازمان",Bank:"بانک",Brokerage:"کارگزاری",Owner:"مالک",CharKhooneSettlement:"چارخونه (تسویه)",CharKhooneRevenue:"چارخونه (درآمد)"};
const id=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/iu.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const object=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const money=(v:unknown):v is string=>typeof v==="string"&&/^[1-9][0-9]{0,27}$/.test(v);
const date=(v:unknown):v is string=>typeof v==="string"&&v.length<=40&&/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/u.test(v)&&Number.isFinite(Date.parse(v));
export function confirmedPaymentPageNumber(v:unknown):number|null{
  if(v===undefined)return 1;
  return typeof v==="string"&&/^[1-9][0-9]{0,4}$/.test(v)&&Number(v)<=10000?Number(v):null;
}
function scopeMatches(value:unknown,scope:ConfirmedPaymentScope,scopeId:string|null){
  return scope==="admin"?scopeId===null&&value===null:id(scopeId)&&id(value)&&value.toLowerCase()===scopeId.toLowerCase();
}
function parseRoute(p:unknown,s:unknown,d:unknown,scope:ConfirmedPaymentScope):p is ConfirmedPaymentPurpose{
  if(typeof p!=="string"||!Object.hasOwn(routeKinds,p))return false;
  const purpose=p as ConfirmedPaymentPurpose,route=routeKinds[purpose];
  if(s!==route[0]||d!==route[1])return false;
  if(scope==="organization")return purpose==="OrganizationShare";
  if(scope==="bank")return purpose!=="MembershipFee"&&purpose!=="BrokerageMonthlyProfitReturn";
  return true;
}
function validReferences(caseRef:unknown,contract:unknown,purpose:ConfirmedPaymentPurpose,scope:ConfirmedPaymentScope):boolean{
  if((caseRef!==null&&!id(caseRef))||(contract!==null&&!id(contract)))return false;
  if(purpose==="BrokerageMonthlyProfitReturn")return scope==="admin"&&caseRef===null&&contract===null;
  if(purpose==="MembershipFee")return scope==="admin";
  if(scope==="organization")return purpose==="OrganizationShare"&&id(caseRef)&&contract===null;
  if(!id(contract))return false;
  // Bank and organization scope require exact related case or consent reference.
  return scope==="admin"||id(caseRef);
}
export function parseConfirmedPaymentPage(raw:unknown,scope:ConfirmedPaymentScope,scopeId:string|null,page:number):ConfirmedPaymentPage|null{
  if(!object(raw)||!scopeMatches(raw.scopeId,scope,scopeId)||confirmedPaymentPageNumber(String(page))!==page||raw.page!==page||raw.pageSize!==25||
    typeof raw.hasMore!=="boolean"||!Array.isArray(raw.items)||raw.items.length>25||(raw.hasMore&&raw.items.length!==25))return null;
  const items:ConfirmedPaymentRow[]=[],seen=new Set<string>();
  for(const item of raw.items){
    if(!object(item)||!id(item.id)||seen.has(item.id.toLowerCase())||!parseRoute(item.purpose,item.sourceKind,item.destinationKind,scope)||
      !validReferences(item.caseReference,item.contractId,item.purpose,scope)||!money(item.amountRial)||item.currency!=="IRR"||!date(item.confirmedAtUtc))return null;
    seen.add(item.id.toLowerCase());
    items.push({id:item.id.toLowerCase(),caseReference:typeof item.caseReference==="string"?item.caseReference.toLowerCase():null,
      contractId:typeof item.contractId==="string"?item.contractId.toLowerCase():null,purpose:item.purpose,sourceKind:routeKinds[item.purpose][0],
      destinationKind:routeKinds[item.purpose][1],amountRial:item.amountRial,currency:"IRR",confirmedAtUtc:item.confirmedAtUtc});
  }
  return {scopeId:scopeId?.toLowerCase()??null,page,pageSize:25,hasMore:raw.hasMore,items};
}
export function confirmedPaymentPath(scope:ConfirmedPaymentScope,scopeId:string|null,page:number|null):string|null{
  if(scope==="admin"?scopeId!==null:!id(scopeId))return null;
  if(page!==null&&confirmedPaymentPageNumber(String(page))!==page)return null;
  const base=scope==="admin"?"/api/v1/admin":"/api/v1/partners/"+(scope==="bank"?"banks":"organizations")+"/"+scopeId!.toLowerCase();
  return base+"/confirmed-payments"+(page===null?"/export":"?page="+page);
}
export function adminConfirmedReadAllowed(target:URL,init:RequestInit){
  if((init.method??"GET").toUpperCase()!=="GET"||init.body!=null||target.hash)return false;
  if(target.pathname==="/api/v1/admin/confirmed-payments/export")return target.search==="";
  if(target.pathname!=="/api/v1/admin/confirmed-payments")return false;
  const pages=target.searchParams.getAll("page");
  return pages.length===1&&[...target.searchParams.keys()].length===1&&confirmedPaymentPageNumber(pages[0])!==null;
}
export function confirmedPaymentReportKind(scope:ConfirmedPaymentScope):ConfirmedPaymentReportKind{return scope+"-confirmed-payments" as ConfirmedPaymentReportKind;}
export function parseConfirmedPaymentExport(raw:unknown,scope:ConfirmedPaymentScope,scopeId:string|null):string[][]|null{
  if(!object(raw)||!scopeMatches(raw.scopeId,scope,scopeId)||raw.report!==confirmedPaymentReportKind(scope)||
    !Array.isArray(raw.rows)||raw.rows.length>10000||Object.keys(raw).some(k=>!["scopeId","report","rows"].includes(k)))return null;
  const rows:string[][]=[];
  for(const row of raw.rows){
    if(!Array.isArray(row)||row.length!==7||!row.every(cell=>typeof cell==="string"&&cell.length<=128)||
      !parseRoute(row[2],row[3],row[4],scope)||!validReferences(row[0]||null,row[1]||null,row[2],scope)||!money(row[5])||!date(row[6]))return null;
    rows.push([row[0]||"—",row[1]||"—",confirmedPaymentPurposeLabels[row[2]],confirmedPartyLabels[routeKinds[row[2]][0]],confirmedPartyLabels[routeKinds[row[2]][1]],row[5],
      new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(row[6]))]);
  }
  return rows;
}

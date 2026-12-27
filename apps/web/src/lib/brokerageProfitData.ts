// Keep this module independent of Next.js so the parser and form contract run in Node tests.
const brokerageId=(value:unknown):value is string=>typeof value==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/iu.test(value)&&value!=="00000000-0000-0000-0000-000000000000";
const brokeragePageNumber=(value:string)=>/^[1-9][0-9]{0,4}$/.test(value)&&Number(value)<=10000?Number(value):null;

export type ResourceMovement = {
  instructionId:string;contractId:string;caseId:string;
  purpose:"BankFunding"|"BrokeragePlacement"|"BrokerageReturn";
  sourceKind:"Bank"|"CharKhooneSettlement"|"Brokerage";
  destinationKind:"Brokerage"|"CharKhooneSettlement";
  amountRial:string;confirmedAtUtc:string;
};
export type MonthlyProfit = {
  id:string;persianYear:number;persianMonth:number;profitRial:string;reportedRatePercent:string|null;
  reportedAtUtc:string;principalInRial:string;principalReturnRial:string;netRecordedRial:string;
  paymentRequested:boolean;paidRial:string;
};
type Page<T>={brokerageId:string;name:string;page:number;hasMore:boolean;items:T[]};
export type ResourcesPage=Page<ResourceMovement>&{
  bankInRial:string;settlementInRial:string;recordedReturnRial:string;netRecordedRial:string;hasConfirmedResources:boolean;
};
export type MonthlyProfitPage=Page<MonthlyProfit>;
export type MonthlyProfitInput={id:string;persianYear:number;persianMonth:number;profitRial:string;reportedRatePercent:string|null};
export type ProfitMutation={action:"report";input:MonthlyProfitInput}|{action:"payment";reportId:string};

const object=(value:unknown):value is Record<string,unknown>=>!!value&&typeof value==="object"&&!Array.isArray(value);
const money=(value:unknown,signed=false,digits=28):value is string=>typeof value==="string"&&
  (signed?/^-?(?:0|[1-9][0-9]*)$/:/^(?:0|[1-9][0-9]*)$/).test(value)&&value!=="-0"&&value.replace("-","").length<=digits;
const rate=(value:unknown):value is string=>typeof value==="string"&&/^-?(?:0|[1-9][0-9]{0,4})(?:\.[0-9]{1,4})?$/.test(value)&&
  Math.abs(Number(value))<=10000;
const year=(value:unknown):value is number=>typeof value==="number"&&Number.isSafeInteger(value)&&value>=1&&value<=9999;
const month=(value:unknown):value is number=>typeof value==="number"&&Number.isSafeInteger(value)&&value>=1&&value<=12;
const timestamp=(value:unknown):value is string=>typeof value==="string"&&value.length<=40&&
  /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/u.test(value)&&Number.isFinite(Date.parse(value));

function parsePage<T>(value:unknown,id:string,page:number,item:(value:unknown)=>T|null,key:(value:T)=>string):Page<T>|null{
  if(!object(value)||!brokerageId(id)||!brokerageId(value.brokerageId)||value.brokerageId.toLowerCase()!==id.toLowerCase()||
    typeof value.name!=="string"||!value.name.trim()||value.name.length>120||brokeragePageNumber(String(page))!==page||
    value.page!==page||typeof value.hasMore!=="boolean"||!Array.isArray(value.items)||value.items.length>25||
    (value.hasMore&&value.items.length!==25)) return null;
  const items:T[]=[],seen=new Set<string>();
  for(const raw of value.items){const parsed=item(raw);if(!parsed||seen.has(key(parsed)))return null;seen.add(key(parsed));items.push(parsed);}
  return {brokerageId:id.toLowerCase(),name:value.name,page,hasMore:value.hasMore,items};
}
function resource(value:unknown):ResourceMovement|null{
  if(!object(value)||!brokerageId(value.instructionId)||!brokerageId(value.contractId)||!brokerageId(value.caseId)||
    !money(value.amountRial)||value.amountRial==="0"||!timestamp(value.confirmedAtUtc))return null;
  const purpose=value.purpose,source=value.sourceKind,destination=value.destinationKind;
  const valid=(purpose==="BankFunding"&&source==="Bank"&&destination==="Brokerage")||
    (purpose==="BrokeragePlacement"&&source==="CharKhooneSettlement"&&destination==="Brokerage")||
    (purpose==="BrokerageReturn"&&source==="Brokerage"&&destination==="CharKhooneSettlement");
  if(!valid)return null;
  return {instructionId:value.instructionId.toLowerCase(),contractId:value.contractId.toLowerCase(),caseId:value.caseId.toLowerCase(),
    purpose,sourceKind:source,destinationKind:destination,amountRial:value.amountRial,confirmedAtUtc:value.confirmedAtUtc};
}
export function parseResourcesPage(value:unknown,id:string,page:number):ResourcesPage|null{
  const result=parsePage(value,id,page,resource,v=>v.instructionId);
  if(!result||!object(value)||!money(value.bankInRial)||!money(value.settlementInRial)||!money(value.recordedReturnRial)||
    !money(value.netRecordedRial,true)||typeof value.hasConfirmedResources!=="boolean")return null;
  if(BigInt(value.bankInRial)+BigInt(value.settlementInRial)-BigInt(value.recordedReturnRial)!==BigInt(value.netRecordedRial))return null;
  if(!value.hasConfirmedResources&&(result.items.length||result.hasMore||[value.bankInRial,value.settlementInRial,value.recordedReturnRial].some(x=>x!=="0")))return null;
  // Totals describe every page, not just currently displayed rows.
  for(const move of result.items){
    const limit=move.purpose==="BankFunding"?value.bankInRial:move.purpose==="BrokeragePlacement"?value.settlementInRial:value.recordedReturnRial;
    if(BigInt(move.amountRial)>BigInt(limit))return null;
  }
  return {...result,bankInRial:value.bankInRial,settlementInRial:value.settlementInRial,recordedReturnRial:value.recordedReturnRial,
    netRecordedRial:value.netRecordedRial,hasConfirmedResources:value.hasConfirmedResources};
}
function monthlyProfit(value:unknown):MonthlyProfit|null{
  if(!object(value)||!brokerageId(value.id)||!year(value.persianYear)||!month(value.persianMonth)||!money(value.profitRial,true)||
    (value.reportedRatePercent!==null&&!rate(value.reportedRatePercent))||!timestamp(value.reportedAtUtc)||
    !money(value.principalInRial)||!money(value.principalReturnRial)||!money(value.netRecordedRial,true)||
    typeof value.paymentRequested!=="boolean"||!money(value.paidRial))return null;
  const amount=BigInt(value.profitRial),paid=BigInt(value.paidRial);
  if(BigInt(value.principalInRial)-BigInt(value.principalReturnRial)!==BigInt(value.netRecordedRial)||
    (value.paymentRequested&&amount<=0n)||(!value.paymentRequested&&paid!==0n)||paid>(amount>0n?amount:0n))return null;
  return {id:value.id.toLowerCase(),persianYear:value.persianYear,persianMonth:value.persianMonth,profitRial:value.profitRial,
    reportedRatePercent:value.reportedRatePercent,reportedAtUtc:value.reportedAtUtc,principalInRial:value.principalInRial,
    principalReturnRial:value.principalReturnRial,netRecordedRial:value.netRecordedRial,paymentRequested:value.paymentRequested,paidRial:value.paidRial};
}
export function parseMonthlyProfitPage(value:unknown,id:string,page:number):MonthlyProfitPage|null{
  const result=parsePage(value,id,page,monthlyProfit,v=>v.id);
  if(!result)return null;
  const periods=new Set(result.items.map(v=>v.persianYear+":"+v.persianMonth));
  return periods.size===result.items.length?result:null;
}

export const localNumber=(value:string)=>value.trim().replace(/[۰-۹٠-٩]/gu,d=>String(d.charCodeAt(0)-(d.charCodeAt(0)>=0x6f0?0x6f0:0x660))).replace("٫",".").replace(/^−/,"-");
export function parseProfitMutation(data:FormData):ProfitMutation|null{
  const fields=(expected:string[])=>expected.every(key=>data.getAll(key).length===1)&&[...data.keys()].every(key=>expected.includes(key));
  const get=(key:string)=>{const value=data.get(key);return typeof value==="string"?value:"";};
  if(get("confirm")!=="yes")return null;
  if(get("action")==="payment"){
    if(!fields(["action","reportId","confirm"])||!brokerageId(get("reportId")))return null;
    return {action:"payment",reportId:get("reportId").toLowerCase()};
  }
  if(get("action")!=="report"||!fields(["action","id","persianYear","persianMonth","profitRial","reportedRatePercent","confirm"])||!brokerageId(get("id")))return null;
  const y=localNumber(get("persianYear")),m=localNumber(get("persianMonth"));
  const profitRial=localNumber(get("profitRial")),r=localNumber(get("reportedRatePercent"));
  if(!/^[1-9][0-9]{0,3}$/.test(y)||!(/^(?:[1-9]|1[0-2])$/.test(m))||
    !year(Number(y))||!month(Number(m))||!money(profitRial,true,20)||(r!==""&&!rate(r)))return null;
  return {action:"report",input:{id:get("id").toLowerCase(),persianYear:Number(y),persianMonth:Number(m),profitRial,reportedRatePercent:r||null}};
}

export function profitMutationPath(id:string,mutation:ProfitMutation):string|null{
  if(!brokerageId(id))return null;
  const root="/api/v1/brokerages/"+id.toLowerCase()+"/monthly-profits";
  return mutation.action==="report"&&brokerageId(mutation.input.id)?root:
    mutation.action==="payment"&&brokerageId(mutation.reportId)?root+"/"+mutation.reportId.toLowerCase()+"/payment-request":null;
}
export function adminBrokerageProfitReadAllowed(target:URL,init:RequestInit){
  if((init.method??"GET").toUpperCase()!=="GET"||init.body!=null||target.hash)return false;
  const match=/^\/api\/v1\/admin\/brokerages\/([0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12})\/(resources|monthly-profits)(\/export)?$/i.exec(target.pathname);
  if(!match||!brokerageId(match[1]))return false;
  if(match[3])return target.search==="";
  const pages=target.searchParams.getAll("page");
  return pages.length===1&&[...target.searchParams.keys()].length===1&&brokeragePageNumber(pages[0])!==null;
}

export type BrokerageProfitReportKind="brokerage-resources"|"brokerage-monthly-profits";
export function isBrokerageProfitReportKind(value:unknown):value is BrokerageProfitReportKind{
  return value==="brokerage-resources"||value==="brokerage-monthly-profits";
}
const reportDate=(value:string)=>timestamp(value)?new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(value)):null;
export function mapBrokerageProfitReportRow(kind:BrokerageProfitReportKind,row:string[]):string[]|null{
  if(kind==="brokerage-resources"){
    if(row.length!==7||!brokerageId(row[0])||!brokerageId(row[1])||!money(row[5])||row[5]==="0")return null;
    const purpose=row[2],source=row[3],destination=row[4],date=reportDate(row[6]);
    if(!date)return null;
    if(purpose==="BankFunding"&&source==="Bank"&&destination==="Brokerage")
      return [row[0],row[1],"دریافت از بانک","بانک","کارگزاری",row[5],date];
    if(purpose==="BrokeragePlacement"&&source==="CharKhooneSettlement"&&destination==="Brokerage")
      return [row[0],row[1],"دریافت از چارخونه","چارخونه","کارگزاری",row[5],date];
    if(purpose==="BrokerageReturn"&&source==="Brokerage"&&destination==="CharKhooneSettlement")
      return [row[0],row[1],"بازگشت به چارخونه","کارگزاری","چارخونه",row[5],date];
    return null;
  }
  if(row.length!==10||!(/^[1-9][0-9]{0,3}$/.test(row[0])&&year(Number(row[0])))||
    !(/^(?:[1-9]|1[0-2])$/.test(row[1])&&month(Number(row[1])))||!money(row[2],true)||
    (row[3]!==""&&!rate(row[3]))||!money(row[4])||!money(row[5])||!money(row[6],true)||
    (row[8]!=="requested"&&row[8]!=="not_requested")||!money(row[9]))return null;
  const date=reportDate(row[7]),amount=BigInt(row[2]),paid=BigInt(row[9]),requested=row[8]==="requested";
  if(!date||BigInt(row[4])-BigInt(row[5])!==BigInt(row[6])||requested&&amount<=0n||!requested&&paid!==0n||
    paid>(amount>0n?amount:0n))return null;
  return [row[0],row[1],row[2],row[3]||"اعلام نشده",row[4],row[5],row[6],date,requested?"درخواست ثبت‌شده":"درخواست ثبت نشده",row[9]];
}

export type EmployeeProfitCapabilities={brokerageId:string;resourcesRead:boolean;profitsReport:boolean;profitsRequest:boolean};
export function parseEmployeeProfitCapabilities(raw:unknown,id:string):EmployeeProfitCapabilities|null{
  if(!object(raw)||!brokerageId(id)||!brokerageId(raw.brokerageId)||raw.brokerageId.toLowerCase()!==id.toLowerCase()||
    Object.keys(raw).length!==4||typeof raw.resourcesRead!=="boolean"||typeof raw.profitsReport!=="boolean"||typeof raw.profitsRequest!=="boolean")return null;
  return {brokerageId:id.toLowerCase(),resourcesRead:raw.resourcesRead,profitsReport:raw.profitsReport,profitsRequest:raw.profitsRequest};
}
export function hasEmployeeProfitAccess(capabilities:EmployeeProfitCapabilities|null):boolean{
  return !!capabilities&&(capabilities.resourcesRead||capabilities.profitsReport||capabilities.profitsRequest);
}

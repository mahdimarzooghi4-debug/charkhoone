const brokerageId=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/iu.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const obj=(x:unknown):x is Record<string,unknown>=>!!x&&typeof x==="object"&&!Array.isArray(x);
const text=(x:unknown):x is string=>typeof x==="string"&&x.length>0&&x.length<=120;
const money=(x:unknown):x is string=>typeof x==="string"&&/^[1-9][0-9]{0,15}$/.test(x)&&BigInt(x)<=1000000000000000n;
const integer=(x:unknown,min:number,max:number):x is number=>typeof x==="number"&&Number.isInteger(x)&&x>=min&&x<=max;
export type PlatformRevenue={brokerageId:string;persianYear:number;persianMonth:number;hasMore:boolean;agreements:{id:string;contractReference:string;ratePercent:string}[];items:{id:string;agreementId:string;contractReference:string;persianYear:number;persianMonth:number;amountRial:string;declaredByAdmin:boolean;paymentRequested:boolean;confirmedAtUtc:string|null}[]};
export function parsePlatformRevenue(x:unknown,id:string):PlatformRevenue|null{
 if(!brokerageId(id)||!obj(x)||x.brokerageId!==id.toLowerCase()||!integer(x.persianYear,1300,1600)||!integer(x.persianMonth,1,12)||typeof x.hasMore!=="boolean"||!Array.isArray(x.agreements)||x.agreements.length>500||!Array.isArray(x.items)||x.items.length>100)return null;
 const agreements:PlatformRevenue["agreements"]=[],items:PlatformRevenue["items"]=[],seen=new Set<string>(),periods=new Set<string>();
 for(const a of x.agreements){if(!obj(a)||!brokerageId(a.id)||seen.has(a.id)||!text(a.contractReference)||typeof a.ratePercent!=="string"||!/^\d{1,3}(?:\.\d{1,4})?$/.test(a.ratePercent)||Number(a.ratePercent)<=0||Number(a.ratePercent)>100)return null;seen.add(a.id);agreements.push({id:a.id,contractReference:a.contractReference,ratePercent:a.ratePercent});}
 for(const r of x.items){if(!obj(r)||!brokerageId(r.id)||!brokerageId(r.agreementId)||!seen.has(r.agreementId)||!text(r.contractReference)||!integer(r.persianYear,1300,1600)||!integer(r.persianMonth,1,12)||!money(r.amountRial)||typeof r.declaredByAdmin!=="boolean"||typeof r.paymentRequested!=="boolean"||(!r.paymentRequested&&r.confirmedAtUtc!==null)||!(r.confirmedAtUtc===null||typeof r.confirmedAtUtc==="string"&&r.confirmedAtUtc.length<=40&&Number.isFinite(Date.parse(r.confirmedAtUtc))))return null;const k=r.agreementId+":"+r.persianYear+":"+r.persianMonth;if(periods.has(k))return null;periods.add(k);items.push({id:r.id,agreementId:r.agreementId,contractReference:r.contractReference,persianYear:r.persianYear,persianMonth:r.persianMonth,amountRial:r.amountRial,declaredByAdmin:r.declaredByAdmin,paymentRequested:r.paymentRequested,confirmedAtUtc:r.confirmedAtUtc});}
 return {brokerageId:id.toLowerCase(),persianYear:x.persianYear,persianMonth:x.persianMonth,hasMore:x.hasMore,agreements,items};
}
const digits=(v:string)=>v.replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660));
export function parsePlatformRevenueForm(f:FormData){
 const fields=["id","agreementId","year","month","amountToman","confirm"];
 if([...f.keys()].some(k=>!fields.includes(k))||fields.some(k=>f.getAll(k).length!==1)||f.get("confirm")!=="yes")return null;
 const id=f.get("id"),agreementId=f.get("agreementId"),year=f.get("year"),month=f.get("month"),amount=f.get("amountToman");
 if(!brokerageId(id)||!brokerageId(agreementId)||typeof year!=="string"||typeof month!=="string"||typeof amount!=="string")return null;
 const yr=digits(year),mo=digits(month),raw=digits(amount).replace(/[٬,]/g,"");
 if(!/^\d{4}$/.test(yr)||!/^\d{1,2}$/.test(mo)||!integer(Number(yr),1300,1600)||!integer(Number(mo),1,12)||!/^[1-9]\d{0,14}$/.test(raw))return null;
 const rial=(BigInt(raw)*10n).toString();if(!money(rial))return null;
 return {id,agreementId,persianYear:Number(yr),persianMonth:Number(mo),amountRial:rial,confirm:true};
}
export function platformRevenueWebEnabled(){return process.env.CHARKHOONE_BROKERAGE_PLATFORM_REVENUE_WEB_ENABLED==="true";}

export function adminPlatformRevenueAllowed(target:URL,init:RequestInit){
 const m=/^\/api\/v1\/admin\/brokerages\/([0-9a-f-]{36})\/platform-revenue$/i.exec(target.pathname);
 return platformRevenueWebEnabled()&&!target.search&&!target.hash&&!!m&&brokerageId(m[1])&&(((init.method??"GET").toUpperCase()==="GET"&&init.body==null)||((init.method??"").toUpperCase()==="POST"&&typeof init.body==="string"));
}

export function parsePlatformRevenuePaymentForm(f:FormData):string|null{
 return [...f.keys()].length===1&&f.getAll("declarationId").length===1&&brokerageId(f.get("declarationId"))?String(f.get("declarationId")):null;
}

const id=(value:unknown):value is string=>typeof value==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(value)&&value!=="00000000-0000-0000-0000-000000000000";
const validName=(value:unknown):value is string=>typeof value==="string"&&value.length<=120&&/^\p{L}[\p{L}\p{M} .‌'-]{1,119}$/u.test(value);
export type BrokerageStaffPreparation={id:string;staffDisplayName:string;mobileSuffix:string;state:"pending"|"created"|"conflict"|"unknown";activationState:"not_started"|"pending"|"activated"|"unknown";membershipPrepared:boolean};
export type BrokerageStaffPreparationPage={partnerId:string;page:number;hasMore:boolean;items:BrokerageStaffPreparation[]};

export function parseBrokerageStaffPreparationPage(value:unknown,partnerId:string,page:number):BrokerageStaffPreparationPage|null {
  if(!id(partnerId)||!Number.isInteger(page)||page<1||page>10000||!value||typeof value!=="object")return null;
  const v=value as Record<string,unknown>;
  if(v.partnerId!==partnerId.toLowerCase()||v.page!==page||typeof v.hasMore!=="boolean"||!Array.isArray(v.items)||v.items.length>25||(v.hasMore&&v.items.length!==25))return null;
  const items:BrokerageStaffPreparation[]=[];
  for(const item of v.items){
    if(!item||typeof item!=="object"||Object.keys(item).some(k=>!["id","staffDisplayName","mobileSuffix","state","activationState","membershipPrepared"].includes(k))||
       !id(item.id)||items.some(x=>x.id===item.id)||!validName(item.staffDisplayName)||typeof item.mobileSuffix!=="string"||!/^\d{4}$/.test(item.mobileSuffix)||
       !["pending","created","conflict","unknown"].includes(item.state)||!["not_started","pending","activated","unknown"].includes(item.activationState)||
       typeof item.membershipPrepared!=="boolean"||(item.membershipPrepared&&(item.state!=="created"||item.activationState!=="activated")))return null;
    items.push({id:item.id,staffDisplayName:item.staffDisplayName,mobileSuffix:item.mobileSuffix,state:item.state,activationState:item.activationState,membershipPrepared:item.membershipPrepared});
  }
  return {partnerId:partnerId.toLowerCase(),page,hasMore:v.hasMore,items};
}

const digits=(v:string)=>v.replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x06f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x0660));
export function parseBrokerageStaffPreparationForm(data:FormData){
  const first=data.get("firstName"),last=data.get("lastName"),username=data.get("username"),mobile=data.get("mobile"),requestId=data.get("requestId");
  if(typeof first!=="string"||typeof last!=="string"||typeof username!=="string"||typeof mobile!=="string"||!id(requestId)||data.get("confirm")!=="yes")return null;
  const firstName=first.trim(),lastName=last.trim(),name=firstName+" "+lastName,login=username.trim(),phone=digits(mobile.trim());
  if(!firstName||!lastName||firstName.length>100||lastName.length>100||!validName(name)||!/^[A-Za-z0-9._@+\-]{3,120}$/.test(login)||!/^09\d{9}$/.test(phone))return null;
  return {requestId,firstName,lastName,username:login,mobile:phone};
}

type Config={enabled:boolean;authorization:string|null;apiOrigin:URL|null;
  browserOrigin:string|null;configuredBrowserOrigin:string|undefined};
export type BrokerageStaffPreparationOperation={type:"list";page:number}|{type:"prepare";input:NonNullable<ReturnType<typeof parseBrokerageStaffPreparationForm>>}|
  {type:"activate"|"prepare-membership";requestId:string};
type Result={type:"list";data:BrokerageStaffPreparationPage}|{type:"prepare"|"activate"|"prepare-membership"};
export async function requestBrokerageStaffPreparation(config:Config,partnerId:string,operation:BrokerageStaffPreparationOperation,fetcher:typeof fetch=fetch):Promise<Result|null>{
  if(!config.enabled||!id(partnerId))return null;
  const authorization=config.authorization,origin=config.apiOrigin;
  if(!authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(authorization)||!origin)return null;
  const base="/api/v1/partners/brokerages/"+partnerId.toLowerCase()+"/staff-provisioning";
  let path=base,method="GET",body:Record<string,string>|undefined;
  if(operation.type==="list"){
    if(!Number.isInteger(operation.page)||operation.page<1||operation.page>10000)return null;
    path+="?page="+operation.page;
  }else{
    if(!config.configuredBrowserOrigin||config.browserOrigin!==config.configuredBrowserOrigin)return null;
    const target=operation.type==="prepare"?operation.input.requestId:operation.requestId;
    if(!id(target))return null;
    path+="/"+target.toLowerCase();
    if(operation.type==="prepare"){
      method="PUT";
      const i=operation.input;
      body={category:"brokerage-staff",partnerId:partnerId.toLowerCase(),username:i.username,mobile:i.mobile,firstName:i.firstName,lastName:i.lastName};
    }else{method="POST";path+="/"+operation.type;}
  }
  try{
    const response=await fetcher(new URL(path,origin),{method,headers:{authorization,accept:"application/json",...(body?{"content-type":"application/json"}:{})},body:body?JSON.stringify(body):undefined,cache:"no-store",redirect:"error",signal:AbortSignal.timeout(10000)});
    if(operation.type==="prepare-membership")return response.status===204?{type:operation.type}:null;
    if(!response.ok)return null;
    const raw=await response.json();
    if(operation.type==="list"){
      const data=parseBrokerageStaffPreparationPage(raw,partnerId,operation.page);return data?{type:"list",data}:null;
    }
    const target=operation.type==="prepare"?operation.input.requestId:operation.requestId;
    if(raw?.id!==target.toLowerCase()||raw.partnerId!==partnerId.toLowerCase()||raw.state!=="created"||
       operation.type==="activate"&&(raw.activationState!=="activated"||raw.mobileVerified!==true||raw.passwordConfirmed!==true))return null;
    return {type:operation.type};
  }catch{return null;}
}

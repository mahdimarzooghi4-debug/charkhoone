// Shared, testable boundary for the delegated bank/organization nomination UI.
// Authority is always checked by the existing API, never inferred from a route or form.
export type PartnerStaffKind = "bank" | "organization";
export type StaffNomination = {
  id: string; partnerId: string; userId: string; nominatedAtUtc: string; cancelledAtUtc: string | null;
};
export type StaffNominationPage = { items: StaffNomination[]; page: number; pageSize: number; hasMore: boolean };
export type ScopedStaffRow = { id:string; displayName:string|null; nominatedAtUtc:string };
export type ScopedStaffWorkspace = { partnerId:string; canList:boolean; canNominate:boolean; canCancel:boolean; items:ScopedStaffRow[]; page:number; pageSize:25; hasMore:boolean; nominationCandidatesAvailable:boolean; canPrepareAccounts?:boolean; candidates?:{id:string;displayName:string;mobileSuffix:string}[] };
export type ScopedStaffPreparation={id:string;staffDisplayName:string;mobileSuffix:string;state:"pending"|"created"|"conflict"|"unknown";activationState:"not_started"|"pending"|"activated"|"unknown";accountBound:boolean};
export type ScopedStaffPreparationPage={partnerId:string;page:number;hasMore:boolean;items:ScopedStaffPreparation[]};
export type ScopedStaffIssuerRoles={partnerId:string;items:{nominationId:string;state:"pending"|"assigned"|"unknown"|null}[]};
export type StaffReadCapability="plans"|"requests"|"cases"|"roster"|"roster-register";
export function isStaffReadCapability(kind:PartnerStaffKind,value:unknown):value is StaffReadCapability{return value==="plans"||(kind==="bank"&&value==="requests")||(kind==="organization"&&(value==="cases"||value==="roster"||value==="roster-register"));}
const accessPath=(value:StaffReadCapability)=>value==="plans"?"plan":value==="requests"?"request":value==="cases"?"case":value==="roster-register"?"roster-register":"roster";
export type ScopedStaffPlanAccess={partnerId:string;canGrant:boolean;grantedNominationIds:string[]};
export type StaffNominationOperation =
  { type: "list"; page: number } |
  { type: "workspace"; page: number } |
  {type:"preparations";page:number}|
  {type:"issuerRoles"}|
  {type:"planAccess";capability?:StaffReadCapability}|
  {type:"grantPlan"|"revokePlan";nominationId:string;capability?:StaffReadCapability}|
  {type:"issueRole";nominationId:string}|
  {type:"activate"|"bind";nominationId:string}|
  { type: "nominate"; nominationId: string; userId: string } |
  {type:"nominateCandidate";nominationId:string;provisioningId:string}|
  {type:"prepare";nominationId:string;username:string;mobile:string;firstName:string;lastName:string}|
  { type: "cancel"; nominationId: string };
export type StaffNominationContext = {
  enabled: boolean; authorization: string | null; apiBaseUrl: string;
  browserOrigin: string | null; configuredBrowserOrigin: string; allowLocalHttp: boolean;
  allowPrivateBankApi?: boolean;
  allowPrivateOrganizationApi?: boolean;
};
export type StaffNominationResult = {type:"planAccess";access:ScopedStaffPlanAccess}|{type:"grantPlan"|"revokePlan";id:string}|{type:"issuerRoles";roles:ScopedStaffIssuerRoles}|{type:"issueRole";id:string}|{type:"preparations";preparations:ScopedStaffPreparationPage}|{type:"activate"|"bind";id:string}|{ type: "workspace"; workspace:ScopedStaffWorkspace } | { type: "list"; page: StaffNominationPage } | { type: "nominate" | "cancel"; entry: StaffNomination } | {type:"nominateCandidate";id:string}|{type:"prepare";id:string};

const record = (v: unknown): v is Record<string,unknown> => typeof v === "object" && v !== null && !Array.isArray(v);
export function isPartnerStaffKind(value: unknown): value is PartnerStaffKind {
  return value === "bank" || value === "organization";
}
export function isStaffNominationId(value: unknown): value is string {
  return typeof value === "string" && /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(value) &&
    value !== "00000000-0000-0000-0000-000000000000";
}
export function staffNominationPage(value: unknown): number {
  return typeof value === "string" && /^[1-9][0-9]{0,4}$/.test(value) && Number(value) <= 10000 ? Number(value) : 1;
}
function isBoundedPage(value: unknown): value is number {
  return Number.isSafeInteger(value) && typeof value === "number" && value >= 1 && value <= 10000;
}
function origin(value: string, allowLocalHttp: boolean): URL | null {
  try {
    const target = new URL(value);
    if (target.username || target.password || target.pathname !== "/" || target.search || target.hash ||
      (target.protocol !== "https:" && !(allowLocalHttp && target.protocol === "http:" &&
        ["127.0.0.1", "localhost"].includes(target.hostname)))) return null;
    return target;
  } catch {
    return null;
  }
}
function isDate(value: unknown): value is string {
  return typeof value === "string" && value.length <= 64 && Number.isFinite(Date.parse(value));
}
function entry(value: unknown, partnerId: string): StaffNomination | null {
  if (!record(value) || !isStaffNominationId(value.id) || !isStaffNominationId(value.partnerId) ||
    value.partnerId.toLowerCase() !== partnerId.toLowerCase() || !isStaffNominationId(value.userId) ||
    !isDate(value.nominatedAtUtc) || (value.cancelledAtUtc !== null && !isDate(value.cancelledAtUtc))) return null;
  return { id:value.id, partnerId:value.partnerId, userId:value.userId,
    nominatedAtUtc:value.nominatedAtUtc, cancelledAtUtc:value.cancelledAtUtc };
}
function parsePage(value: unknown, partnerId: string, requestedPage: number): StaffNominationPage | null {
  if (!record(value) || value.page !== requestedPage || value.pageSize !== 25 || typeof value.hasMore !== "boolean" ||
      !Array.isArray(value.items) || value.items.length > 25) return null;
  const items: StaffNomination[] = [], ids = new Set<string>(), users = new Set<string>();
  for (const item of value.items) {
    const row = entry(item, partnerId);
    if (!row || row.cancelledAtUtc !== null || ids.has(row.id.toLowerCase()) || users.has(row.userId.toLowerCase())) return null;
    ids.add(row.id.toLowerCase()); users.add(row.userId.toLowerCase()); items.push(row);
  }
  return { items, page: requestedPage, pageSize:25, hasMore:value.hasMore };
}
function parseWorkspace(value:unknown,partnerId:string,requestedPage:number):ScopedStaffWorkspace|null {
  if(!record(value)||!isStaffNominationId(value.partnerId)||value.partnerId.toLowerCase()!==partnerId.toLowerCase()||
    typeof value.canList!=="boolean"||typeof value.canNominate!=="boolean"||typeof value.canCancel!=="boolean"||
    (!value.canList&&!value.canNominate&&!value.canCancel)||value.page!==requestedPage||value.pageSize!==25||
    typeof value.hasMore!=="boolean"||typeof value.nominationCandidatesAvailable!=="boolean"||!Array.isArray(value.items)||
    value.items.length>25||(!value.canList&&(value.items.length!==0||value.hasMore)))return null;
  const items:ScopedStaffRow[]=[],seen=new Set<string>();
  for(const item of value.items){
    if(!record(item)||!isStaffNominationId(item.id)||!isDate(item.nominatedAtUtc)||seen.has(item.id.toLowerCase())||
      (item.displayName!==null&&(typeof item.displayName!=="string"||item.displayName!==item.displayName.trim()||/\b(?:[a-f0-9]{32}|[a-f0-9]{64})\b/i.test(item.displayName)||!/^\p{L}[\p{L}\p{M} .‌'-]{1,119}$/u.test(item.displayName))))return null;
    seen.add(item.id.toLowerCase());items.push({id:item.id,displayName:item.displayName,nominatedAtUtc:item.nominatedAtUtc});
  }
  let extras:Pick<ScopedStaffWorkspace,"canPrepareAccounts"|"candidates">={};
  if(value.canPrepareAccounts!==undefined||value.candidates!==undefined||value.nominationCandidatesAvailable){
    if(typeof value.canPrepareAccounts!=="boolean"||!Array.isArray(value.candidates)||value.candidates.length>25||
      (!value.canPrepareAccounts&&(value.candidates.length>0||value.nominationCandidatesAvailable))||
      (value.canPrepareAccounts&&!value.canNominate)||value.nominationCandidatesAvailable!==(value.candidates.length>0))return null;
    const ids=new Set<string>(),labels=new Set<string>(),candidates:NonNullable<ScopedStaffWorkspace["candidates"]>=[];
    for(const c of value.candidates){
      if(!record(c)||!isStaffNominationId(c.id)||ids.has(c.id)||typeof c.displayName!=="string"||
        !/^\p{L}[\p{L}\p{M} .‌'-]{1,119}$/u.test(c.displayName)||typeof c.mobileSuffix!=="string"||!/^\d{4}$/.test(c.mobileSuffix)||
        labels.has(c.displayName+c.mobileSuffix))return null;
      ids.add(c.id);labels.add(c.displayName+c.mobileSuffix);candidates.push({id:c.id,displayName:c.displayName,mobileSuffix:c.mobileSuffix});
    }
    extras={canPrepareAccounts:value.canPrepareAccounts,candidates};
  }
  return {partnerId:value.partnerId,canList:value.canList,canNominate:value.canNominate,canCancel:value.canCancel,items,page:requestedPage,pageSize:25,hasMore:value.hasMore,nominationCandidatesAvailable:value.nominationCandidatesAvailable,...extras};
}

export function parseScopedStaffPreparationPage(value:unknown,partnerId:string,page:number):ScopedStaffPreparationPage|null {
  if(!isStaffNominationId(partnerId)||!isBoundedPage(page)||!record(value)||value.partnerId!==partnerId.toLowerCase()||
    value.page!==page||typeof value.hasMore!=="boolean"||!Array.isArray(value.items)||value.items.length>25||(value.hasMore&&value.items.length!==25))return null;
  const items:ScopedStaffPreparation[]=[];
  for(const item of value.items){
    if(!item||typeof item!=="object"||Object.keys(item).some(k=>!["id","staffDisplayName","mobileSuffix","state","activationState","accountBound"].includes(k))||
      !isStaffNominationId(item.id)||items.some(x=>x.id===item.id)||typeof item.staffDisplayName!=="string"||!/^\p{L}[\p{L}\p{M} .‌'-]{1,119}$/u.test(item.staffDisplayName)||
      typeof item.mobileSuffix!=="string"||!/^\d{4}$/.test(item.mobileSuffix)||!["pending","created","conflict","unknown"].includes(item.state)||
      !["not_started","pending","activated","unknown"].includes(item.activationState)||typeof item.accountBound!=="boolean"||
      (item.accountBound&&(item.state!=="created"||item.activationState!=="activated")))return null;
    items.push({id:item.id,staffDisplayName:item.staffDisplayName,mobileSuffix:item.mobileSuffix,state:item.state,activationState:item.activationState,accountBound:item.accountBound});
  }
  return {partnerId:partnerId.toLowerCase(),page,hasMore:value.hasMore,items};
}

export function parseScopedStaffIssuerRoles(value:unknown,partnerId:string):ScopedStaffIssuerRoles|null{
 if(!isStaffNominationId(partnerId)||!record(value)||value.partnerId!==partnerId.toLowerCase()||
  !Array.isArray(value.items)||value.items.length>1000)return null;
 const items:ScopedStaffIssuerRoles["items"]=[];
 for(const raw of value.items){
  if(!raw||typeof raw!=="object"||Object.keys(raw).some(k=>!["nominationId","state"].includes(k))||!isStaffNominationId(raw.nominationId)||
    ![null,"pending","assigned","unknown"].includes(raw.state)||items.some(x=>x.nominationId===raw.nominationId))return null;
  items.push({nominationId:raw.nominationId,state:raw.state});
 }
 return {partnerId:partnerId.toLowerCase(),items};
}

export async function requestPartnerStaffNominations(context:StaffNominationContext,
  kind: PartnerStaffKind, partnerId: string, operation: StaffNominationOperation,
  fetcher: typeof fetch = fetch): Promise<StaffNominationResult | null> {
  if (!context.enabled || !isPartnerStaffKind(kind) || !isStaffNominationId(partnerId) ||
    !context.authorization || !/^Bearer [A-Za-z0-9._-]+$/i.test(context.authorization)) return null;
  // The only non-TLS production hop is the exact internal service on the
  // private release network; browser origin validation below remains HTTPS.
  const base = ((kind === "bank" && context.allowPrivateBankApi)||(kind === "organization" && context.allowPrivateOrganizationApi)) &&
    ["http://api:8080", "http://api:8080/"].includes(context.apiBaseUrl)
    ? new URL("http://api:8080/") : origin(context.apiBaseUrl, context.allowLocalHttp);
  if (!base) return null;
  const path = "/api/v1/partners/" + (kind === "bank" ? "banks" : "organizations") + "/" + partnerId + "/staff-nominations";
  let target: URL, method:string, body: string | undefined;
  if(operation.type==="issuerRoles"){method="GET";target=new URL(path+"/employee-role-status",base);}
  else if(operation.type==="planAccess"){const cap=operation.capability??"plans";if(!isStaffReadCapability(kind,cap))return null;method="GET";target=new URL(path+"/employee-"+accessPath(cap)+"-access",base);}
  else if(operation.type==="preparations"){
    if(!isBoundedPage(operation.page))return null;method="GET";target=new URL(path.replace("/staff-nominations","/staff-provisioning")+"?page="+operation.page,base);
  } else if (operation.type === "list" || operation.type === "workspace") {
    if (!isBoundedPage(operation.page)) return null;
    method = "GET"; target = new URL(path + (operation.type==="workspace"?"/workspace?page="+operation.page:"?page="+operation.page+"&pageSize=25"), base);
  } else {
    const expected = origin(context.configuredBrowserOrigin, context.allowLocalHttp);
    if (!expected || expected.origin !== context.configuredBrowserOrigin || context.browserOrigin !== expected.origin ||
      !isStaffNominationId(operation.nominationId)) return null;
    if (operation.type === "nominate") {
      if (!isStaffNominationId(operation.userId)) return null;
      method = "PUT"; target = new URL(path + "/" + operation.nominationId, base);
      body = JSON.stringify({ userId:operation.userId });
    } else if(operation.type==="nominateCandidate"){
      if(!isStaffNominationId(operation.provisioningId)) return null;
      method="PUT";target=new URL(path+"/"+operation.nominationId,base);
      body=JSON.stringify({provisioningId:operation.provisioningId});
    } else if(operation.type==="prepare"){
      const {username,mobile,firstName,lastName}=operation;
      if(!/^[A-Za-z0-9._@+\-]{3,120}$/.test(username)||!/^09[0-9]{9}$/.test(mobile)||
        !firstName||!lastName||firstName.length>100||lastName.length>100||!/^\p{L}[\p{L}\p{M} .‌'-]{1,119}$/u.test(firstName+" "+lastName))return null;
      method="PUT";target=new URL(path.replace("/staff-nominations","/staff-provisioning")+"/"+operation.nominationId,base);
      body=JSON.stringify({category:kind==="bank"?"bank-staff":"organization-staff",partnerId,username,mobile,firstName,lastName});
    } else if(operation.type==="grantPlan"||operation.type==="revokePlan"){
      const cap=operation.capability??"plans";if(!isStaffReadCapability(kind,cap))return null;
      method=operation.type==="grantPlan"?"PUT":"POST";target=new URL(path+"/"+operation.nominationId+"/"+accessPath(cap)+"-access"+(operation.type==="revokePlan"?"/revoke":""),base);
    } else if(operation.type==="issueRole"){
      method="POST";target=new URL(path+"/"+operation.nominationId+"/issuer-role",base);
    } else if(operation.type==="activate"||operation.type==="bind"){
      method="POST";target=new URL(path.replace("/staff-nominations","/staff-provisioning")+"/"+operation.nominationId+"/"+operation.type,base);
    } else if (operation.type === "cancel") {
      method = "POST"; target = new URL(path + "/" + operation.nominationId + "/cancel", base);
    } else return null;
  }
  try {
    const response = await fetcher(target, { method, headers:{authorization:context.authorization,accept:"application/json",
      ...(body !== undefined ? {"content-type":"application/json"} : {})}, body, cache:"no-store", redirect:"error",
      signal:AbortSignal.timeout(8000) });
    if(operation.type==="grantPlan"||operation.type==="revokePlan")return response.status===204?{type:operation.type,id:operation.nominationId}:null;
    if(operation.type==="bind")return response.status===204?{type:"bind",id:operation.nominationId}:null;
    if(operation.type==="issueRole")return response.status===204?{type:"issueRole",id:operation.nominationId}:null;
    if (!response.ok) return null;
    const value:unknown = await response.json();
    if(operation.type==="planAccess"){
      if(!record(value)||Object.keys(value).some(k=>!["partnerId","canGrant","grantedNominationIds"].includes(k))||value.partnerId!==partnerId.toLowerCase()||typeof value.canGrant!=="boolean"||!Array.isArray(value.grantedNominationIds)||value.grantedNominationIds.length>1000||!value.grantedNominationIds.every(isStaffNominationId)||new Set(value.grantedNominationIds).size!==value.grantedNominationIds.length)return null;
      return {type:"planAccess",access:{partnerId:value.partnerId,canGrant:value.canGrant,grantedNominationIds:value.grantedNominationIds}};
    }
    if(operation.type==="issuerRoles"){const roles=parseScopedStaffIssuerRoles(value,partnerId);return roles?{type:"issuerRoles",roles}:null;}
    if(operation.type==="preparations"){const preparations=parseScopedStaffPreparationPage(value,partnerId,operation.page);return preparations?{type:"preparations",preparations}:null;}
    if(operation.type==="activate")return record(value)&&value.id===operation.nominationId&&value.partnerId===partnerId&&value.state==="created"&&value.activationState==="activated"&&value.mobileVerified===true&&value.passwordConfirmed===true?{type:"activate",id:operation.nominationId}:null;
    if(operation.type==="workspace"){
      const workspace=parseWorkspace(value,partnerId,operation.page);
      return workspace?{type:"workspace",workspace}:null;
    }
    if (operation.type === "list") {
      const page = parsePage(value, partnerId, operation.page);
      return page ? { type:"list", page } : null;
    }
    if(operation.type==="prepare")return record(value)&&value.id===operation.nominationId&&value.partnerId===partnerId&&value.state==="created"?{type:"prepare",id:value.id}:null;
    const row = entry(value, partnerId);
    if (!row || row.id.toLowerCase() !== operation.nominationId.toLowerCase()) return null;
    if (operation.type === "nominate" && (row.userId.toLowerCase() !== operation.userId.toLowerCase() || row.cancelledAtUtc !== null))
      return null;
    if(operation.type==="nominateCandidate")return row.cancelledAtUtc===null?{type:"nominateCandidate",id:row.id}:null;
    if (operation.type === "cancel" && row.cancelledAtUtc === null) return null;
    return { type:operation.type, entry:row };
  } catch {
    return null;
  }
}

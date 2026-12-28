import { adminUserDigits } from "@/lib/adminUserDisplay";
import Link from "next/link";
import { getPlatformUsers, pilotApiRequest, type PlatformUserListResponse } from "@/lib/pilotOperations";
import { isUuid } from "@/lib/adminPartnerPeople";
import { readProvisioning, scopedAppointmentTarget } from "@/lib/adminAccountProvisioning";
export async function readAccountSelection(rawSearch:string|undefined,rawSubject:string|undefined,rawPage:string|undefined, scoped?:{id:string;kind:string;partner:string},filter?:{kind:string;partner:string}) {
  const search=(rawSearch??"").trim().slice(0,120), parsed=Number(rawPage??"1");
  const page=Number.isSafeInteger(parsed)&&parsed>=1&&parsed<=10000?parsed:1;
  let accounts:PlatformUserListResponse|undefined;
  if(scoped){
    let userId:string|undefined;
    let scopedStaff=false;
    try{
      const record=await readProvisioning(scoped.id);
      if(record.id===scoped.id){userId=scopedAppointmentTarget(record,scoped.kind,scoped.partner);scopedStaff=record.category==="bank-staff"||record.category==="organization-staff";}
    }catch{/* No fallback to a different person or a query-supplied subject. */}
    return {search,page,accounts,selected:undefined,userId,scopedId:scoped.id,scopedStaff};
  }
  try{accounts=await getPlatformUsers(search,page,25);}catch{}
  if(filter&&accounts){
    const checked=await Promise.all(accounts.items.map(async u=>{
      if(!u.enabled||u.isPlatformAdmin||u.isCurrent||!isUuid(u.provisioningId))return null;
      try{const r=await readProvisioning(u.provisioningId);return r.id===u.provisioningId&&r.subject===u.id&&scopedAppointmentTarget(r,filter.kind,filter.partner)?u:null;}catch{return null;}
    }));
    accounts={...accounts,items:checked.filter((u):u is NonNullable<typeof u>=>u!==null)};
  }
  const selected=accounts?.items.find(x=>x.id===rawSubject&&x.enabled&&isUuid(x.id));
  let userId:string|undefined;
  if(selected){try{const result=await pilotApiRequest<{userId:string}>(`/api/v1/admin/users/${selected.id}/internal-identity`);if(isUuid(result.userId))userId=result.userId;}catch{}}
  return {search,page,accounts,selected,userId,scopedId:undefined,scopedStaff:false};
}
export function AccountPicker({selection,target,kind,partner}:{selection:Awaited<ReturnType<typeof readAccountSelection>>;target:"brokerage"|"people"|"internal";kind:string;partner:string}) {
  const path=target==="internal"?"/admin/users/internal-staff":target==="brokerage"?"/admin/partners/brokerage-people":"/admin/partners/people";
  if(selection.scopedId!==undefined)return <section className="admin-users__create"><h2>حساب همین درخواست</h2>
    {selection.userId?<p>هویت حساب و مجموعه تأیید شد.</p>:<p role="alert">این حساب قابل معرفی نیست.</p>}
    <Link className="admin-flow-button admin-flow-button--secondary" href={"/admin/users?provisioningId="+encodeURIComponent(selection.scopedId)}>بازگشت به درخواست ساخت حساب ‹</Link>
  </section>;
  const href=(page:number,subject?:string)=>path+"?"+new URLSearchParams({kind,partner,search:selection.search,accountPage:String(page),...(subject?{subject}:{})});
  return <section className="admin-users__create"><h2>انتخاب کاربر</h2>
    <form action={path} method="get" className="admin-users__search-form admin-partner-account-search"><input type="hidden" name="kind" value={kind}/><input type="hidden" name="partner" value={partner}/><label>جست‌وجوی حساب<input name="search" defaultValue={selection.search} maxLength={120}/></label><button type="submit">جست‌وجو</button></form>
    {selection.accounts?<><div className="admin-users__table-wrap"><table className="admin-users__live-table"><thead><tr><th>نام کاربری</th><th>نام</th><th>وضعیت</th><th>انتخاب</th></tr></thead><tbody>{selection.accounts.items.map(u=><tr key={u.id}><td>{adminUserDigits(u.username)}</td><td>{adminUserDigits([u.firstName,u.lastName].filter(Boolean).join(" ")||"نام ثبت‌شده در دسترس نیست")}</td><td>{u.enabled?"فعال":"غیرفعال"}</td><td>{u.enabled&&isUuid(u.id)?<Link className="admin-flow-button admin-flow-button--secondary admin-flow-button--compact" href={href(selection.page,u.id)}>انتخاب ‹</Link>:null}</td></tr>)}</tbody></table></div>
    {selection.accounts.items.length===0?<p>حسابی یافت نشد.</p>:null}
    {selection.page>1?<Link href={href(selection.page-1)}>صفحه قبل</Link>:null} {selection.accounts.hasMore&&selection.page<10000?<Link href={href(selection.page+1)}>صفحه بعد</Link>:null}
    </>:<p role="alert">فهرست حساب‌ها در دسترس نیست.</p>}
    {selection.selected?<><p>حساب انتخاب‌شده: {adminUserDigits(selection.selected.username)}</p>{selection.userId?<p>اتصال حساب تأیید شد.</p>:<><p>ابتدا حساب را به چارخونه متصل کنید.</p>
      <form method="post" action="/admin/api/partners/bind-account"><input type="hidden" name="target" value={target}/><input type="hidden" name="kind" value={kind}/><input type="hidden" name="partner" value={partner}/><input type="hidden" name="subject" value={selection.selected.id}/><input type="hidden" name="search" value={selection.search}/><input type="hidden" name="accountPage" value={selection.page}/><button className="admin-flow-button admin-flow-button--primary" type="submit">اتصال حساب</button></form></>}</>:null}
  </section>;
}

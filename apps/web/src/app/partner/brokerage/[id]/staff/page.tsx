import { headers } from "next/headers";
import { notFound, redirect } from "next/navigation";
import { isId, staffRequest } from "./staffApi";
import styles from "./staff.module.css";
import Link from "next/link";
import { LeftArrow, BrokeragePortalFrame, PortalHeading } from "../../BrokeragePortalFrame";
import { getBrokerageOverview } from "../../portalApi";
import { brokerageHumanName, identifyBrokerageStaff } from "@/lib/brokerageDisplay";

export const dynamic = "force-dynamic";
const roles = { manager: "مدیر کارگزاری", viewer: "فقط مشاهده", operations: "عملیات" };

export default async function BrokerageStaffPage({ params, searchParams }: {
  params: Promise<{ id: string }>;
  searchParams: Promise<{ error?: string }>;
}) {
  const { id } = await params;
  if (!isId(id)) notFound();
  const [staff, partner] = await Promise.all([staffRequest(id), getBrokerageOverview(id)]);
  if (!staff || !partner) notFound();
  const path = `/partner/brokerage/${id}/staff`;
  const error = (await searchParams).error === "1";

  async function update(data: FormData) {
    "use server";
    const origin = process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ORIGIN;
    if (!origin || (await headers()).get("origin") !== origin) notFound();
    const userId = data.get("userId");
    const role = data.get("role");
    const action = data.get("action");
    if (typeof userId !== "string" || !isId(userId)) redirect(path + "?error=1");
    if (action !== "activate" && action !== "deactivate") redirect(path + "?error=1");
    if (action === "activate" && role !== "viewer" && role !== "operations") redirect(path + "?error=1");
    const current=await staffRequest(id);
    if(!current||!identifyBrokerageStaff(current,userId))redirect(path+"?error=1");
    const result = await staffRequest(id, action === "deactivate"
      ? { userId, active: false } : { userId, active: true, role: role as "viewer" | "operations" });
    const confirmed=result?.length===1&&result[0].userId===userId&&result[0].isActive===(action==="activate")&&(action==="deactivate"||result[0].role===role);
    redirect(confirmed ? path : path + "?error=1");
  }

  return <BrokeragePortalFrame partner={partner} active="settings">
    <PortalHeading title="کارکنان کارگزاری" description="مدیریت کارکنان و اختیارات همین مجموعه"/><section className="brokerage-live-surface brokerage-section"><Link href={`/partner/brokerage/${id}/settings`} className={styles.back}>تنظیمات <LeftArrow/></Link>
    <p>کاربران معرفی‌شده و نقش‌ آن‌ها را در این بخش مدیریت کنید.</p>
    {error && <p role="alert">تغییر ثبت نشد. دسترسی و وضعیت تازهٔ کاربر را بررسی کنید.</p>}
    {staff.length === 0 && <p role="status">هنوز کاربری معرفی نشده است.</p>}
    <ul className={styles.people}>{staff.map(user => <li key={user.userId} className={styles.person}>
      <div>
        <strong>{brokerageHumanName(user.name) ?? "نام ثبت نشده"}</strong>
        <p>{user.role ? roles[user.role] : "در انتظار تعیین سمت"} <span className={user.isActive?styles.active:styles.inactive}>{user.isActive ? "فعال" : "غیرفعال"}</span></p>
      </div>
      {identifyBrokerageStaff(staff,user.userId) && <form action={update} className={styles.controls}>
        <input type="hidden" name="userId" value={user.userId} />
        <label>نقش <select name="role" defaultValue={user.role || "viewer"}>
          <option value="viewer">{roles.viewer}</option><option value="operations">{roles.operations}</option>
        </select></label>
        <button type="submit" name="action" value="activate">{user.isActive ? "ذخیره سمت" : "فعال‌کردن کاربر"}</button>
        {user.isActive && <button type="submit" name="action" value="deactivate">غیرفعال‌کردن</button>}
      </form>}
      {user.role!=="manager"&&!identifyBrokerageStaff(staff,user.userId)&&<small>نام کاربر مشخص نیست.</small>}
    </li>)}</ul>
  </section></BrokeragePortalFrame>;
}

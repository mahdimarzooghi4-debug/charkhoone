"use client";

import Link from "next/link";
import { useState, type FormEvent } from "react";
import BrokerageSettingsPage from "../../page";

type UserRecord = {
  name: string;
  mobile: string;
  role: string;
  access: string;
  status: "فعال" | "غیرفعال";
};

const roleToKey: Record<string,string> = {
  "مدیر پنل":"panel-manager",
  "عملیات مالی":"finance-operations",
  "کارشناس عملیات":"operations-specialist",
  "ناظر":"observer",
};
const accessToKey: Record<string,string> = {
  "کامل":"full",
  "مالی و انتقال":"finance-transfer",
  "پرونده‌ها و منابع":"cases-resources",
  "فقط مشاهده":"read-only",
};
export function ManageUserForm({ id, initial: user }: { id: string; initial: UserRecord }) {
  const [role, setRole] = useState(roleToKey[user.role] ?? user.role);
  const [access, setAccess] = useState(accessToKey[user.access] ?? user.access);

  const [notice, setNotice] = useState("");

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setNotice("هیچ تغییری ذخیره نشد. مدیریت واقعی کاربران در این پیش‌نمایش فعال نیست.");
  }

  return (
    <div className="brokerage-manage-user" data-node-id="405:2" data-name="Brokerage / Settings / Manage User">
      <BrokerageSettingsPage />
      <div className="brokerage-manage-user__backdrop" aria-hidden="true" />
      <section className="brokerage-manage-user__modal" role="dialog" aria-modal="true" aria-labelledby="brokerage-manage-user-title">
        <header className="brokerage-manage-user__header">
          <Link className="brokerage-manage-user__close" href="/brokerage/settings" aria-label="بستن پنجره مدیریت کاربر">×</Link>
          <div className="brokerage-manage-user__header-copy"><h1 id="brokerage-manage-user-title">پیش‌نمایش کاربر</h1><p>ویرایش نقش، سطح دسترسی و وضعیت کاربر</p></div>
        </header>

        <form className="brokerage-manage-user__form" onSubmit={save}>
          <label className="brokerage-manage-user__field"><span>نام و نام خانوادگی</span><input type="text" value={user.name} readOnly aria-readonly="true" /></label>
          <label className="brokerage-manage-user__field"><span>شماره موبایل</span><input type="text" value={user.mobile} readOnly aria-readonly="true" dir="rtl" /></label>
          <label className="brokerage-manage-user__field"><span>نقش</span><select name="role" value={role} onChange={(event) => setRole(event.target.value)}><option value="panel-manager">مدیر پنل</option><option value="finance-operations">عملیات مالی</option><option value="operations-specialist">کارشناس عملیات</option><option value="observer">ناظر</option></select></label>
          <label className="brokerage-manage-user__field"><span>سطح دسترسی</span><select name="access" value={access} onChange={(event) => setAccess(event.target.value)}><option value="full">کامل</option><option value="finance-transfer">مالی و انتقال</option><option value="cases-resources">پرونده‌ها و منابع</option><option value="read-only">فقط مشاهده</option></select></label>

          <p className="brokerage-manage-user__note">وضعیت نمونه {user.status} است؛ هیچ تغییر واقعی یا محلی ذخیره نمی‌شود.</p>

          {notice && <p role="status">{notice}</p>}
          <div className="brokerage-manage-user__actions">
            {user.status === "فعال" ? (
              <Link className="brokerage-manage-user__button brokerage-manage-user__button--secondary" href={`/brokerage/settings/users/${id}/deactivate`}>غیرفعال کردن</Link>
            ) : (
              <button className="brokerage-manage-user__button brokerage-manage-user__button--secondary" type="button" onClick={() => setNotice("وضعیت هیچ حسابی در پیش‌نمایش تغییر نمی‌کند.")}>پیش‌نمایش تغییر وضعیت</button>
            )}
            <button className="brokerage-manage-user__button brokerage-manage-user__button--primary" type="submit">بررسی تغییرات نمونه</button>
          </div>
        </form>
      </section>
    </div>
  );
}

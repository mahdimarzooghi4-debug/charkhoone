"use client";

import Link from "next/link";
import { useEffect, useState, type FormEvent } from "react";
import BrokerageSettingsPage from "../../page";

const USERS_KEY = "charkhoone.brokerage.preview.users";
const OVERRIDES_KEY = "charkhoone.brokerage.preview.user-overrides";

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
export function ManageUserForm({ id, initial }: { id: string; initial: UserRecord | null }) {
  const [user, setUser] = useState<UserRecord | null>(initial);
  const [role, setRole] = useState(initial ? (roleToKey[initial.role] ?? initial.role) : "");
  const [access, setAccess] = useState(initial ? (accessToKey[initial.access] ?? initial.access) : "");

  const [notice, setNotice] = useState("");

  useEffect(() => {
    try {
      const rawUsers = window.localStorage.getItem(USERS_KEY);
      const added = rawUsers ? JSON.parse(rawUsers) : [];
      const found = Array.isArray(added) ? added.find((item) => item?.slug === id) : null;

      if (!initial && !found) {
        setUser(null);
        return;
      }

      const rawOverrides = window.localStorage.getItem(OVERRIDES_KEY);
      const overrides = rawOverrides ? JSON.parse(rawOverrides) : {};
      const override = overrides && typeof overrides === "object" ? overrides[id] : undefined;

      const merged = {
        ...initial,
        ...(found ? {
          name: String(found.name ?? initial?.name ?? "کاربر نمونه"),
          mobile: String(found.mobile ?? "—"),
          role: String(found.role ?? initial?.role ?? "ناظر"),
          access: String(found.access ?? initial?.access ?? "فقط مشاهده"),
          status: found.status === "غیرفعال" ? "غیرفعال" as const : "فعال" as const,
        } : {}),
        ...(override ?? {}),
      };
      setUser(merged);
      setRole(roleToKey[merged.role] ?? merged.role);
      setAccess(accessToKey[merged.access] ?? merged.access);
    } catch {
      setUser(initial);
    }
  }, [id, initial]);

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setNotice("هیچ تغییری ذخیره نشد. مدیریت واقعی کاربران در این پیش‌نمایش فعال نیست.");
  }

  if (!user) return <section><p role="status">این کاربر نمونه در این مرورگر وجود ندارد.</p>
    <Link href="/brokerage/settings">بازگشت به تنظیمات</Link></section>;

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
            {user.status === "فعال" && !id.startsWith("preview-") ? (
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

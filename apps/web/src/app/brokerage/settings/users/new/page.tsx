"use client";

import Link from "next/link";
import { useState, type FormEvent } from "react";
import BrokerageSettingsPage from "../../page";

export default function BrokerageSettingsAddUserPage() {
  const [role, setRole] = useState("operations-specialist");
  const [access, setAccess] = useState("cases-resources");
  const [error, setError] = useState("");

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError("این پیش‌نمایش است؛ هیچ کاربر یا سطح دسترسی‌ای ایجاد یا ذخیره نشد.");
  }

  return (
    <div className="brokerage-add-user" data-node-id="399:2" data-name="Brokerage / Settings / Add User">
      <BrokerageSettingsPage />
      <div className="brokerage-add-user__backdrop" aria-hidden="true" />
      <section className="brokerage-add-user__modal" role="dialog" aria-modal="true" aria-labelledby="brokerage-add-user-title">
        <header className="brokerage-add-user__header">
          <Link className="brokerage-add-user__close" href="/brokerage/settings" aria-label="بستن پنجره افزودن کاربر">×</Link>
          <div className="brokerage-add-user__header-copy"><h1 id="brokerage-add-user-title">افزودن کاربر</h1><p>نمونهٔ نقش‌ و دسترسی کارگزاری، بدون ثبت کاربر</p></div>
        </header>

        <form className="brokerage-add-user__form" onSubmit={submit}>
          <label className="brokerage-add-user__field"><span>نقش</span><select name="role" value={role} onChange={(event) => setRole(event.target.value)}><option value="panel-manager">مدیر پنل</option><option value="finance-operations">عملیات مالی</option><option value="operations-specialist">کارشناس عملیات</option><option value="observer">ناظر</option></select></label>
          <label className="brokerage-add-user__field"><span>سطح دسترسی</span><select name="access" value={access} onChange={(event) => setAccess(event.target.value)}><option value="full">کامل</option><option value="finance-transfer">مالی و انتقال</option><option value="cases-resources">پرونده‌ها و منابع</option><option value="read-only">فقط مشاهده</option></select></label>

          <p className="brokerage-add-user__note">برای تعریف کاربر واقعی، پنل باید به ورود سازمانی و درخواست مجاز کارگزاری متصل باشد.</p>
          {error && <p className="brokerage-add-user__note" role="alert" style={{ color: "#b42318" }}>{error}</p>}

          <div className="brokerage-add-user__actions">
            <Link className="brokerage-add-user__button brokerage-add-user__button--secondary" href="/brokerage/settings">انصراف</Link>
            <button className="brokerage-add-user__button brokerage-add-user__button--primary" type="submit">پیش‌نمایش نقش</button>
          </div>
        </form>
      </section>
    </div>
  );
}

import Link from "next/link";

export default function AdminUserDetailPage() {
  return (
    <section className="admin-user-detail" data-name="Admin / User Detail">
      <header className="admin-user-detail__header">
        <Link className="admin-user-detail__back" href="/admin/users">
          بازگشت به کاربران
        </Link>
        <div className="admin-user-detail__heading">
          <h1>جزئیات کاربر</h1>
          <p>نمای فهرست، جست‌وجو و وضعیت حساب از صفحهٔ کاربران انجام می‌شود.</p>
        </div>
      </header>

      <section className="admin-users__empty" role="status">
        <strong>جزئیات جداگانهٔ حساب در این نسخه ارائه نشده است.</strong>
        <p>
          برای مشاهده یا تغییر وضعیت حساب، به فهرست کاربران برگردید. این پنل رمز کاربر را نمایش نمی‌دهد.
        </p>
      </section>
    </section>
  );
}

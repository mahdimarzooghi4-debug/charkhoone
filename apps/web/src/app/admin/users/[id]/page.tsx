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
          <p>این بخش هنوز به حساب‌های واقعی متصل نشده است.</p>
        </div>
      </header>

      <section className="admin-users__empty" role="status">
        <strong>اطلاعات ساختگی نمایش داده نمی‌شود.</strong>
        <p>
          جزئیات حساب پس از راه‌اندازی هویت مستقل و اتصال پنل مدیریت به فهرست واقعی
          کاربران در دسترس قرار می‌گیرد.
        </p>
      </section>
    </section>
  );
}

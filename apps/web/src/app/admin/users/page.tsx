export default function AdminUsersPage() {
  return (
    <section className="admin-users" data-name="Admin / Users">
      <header className="admin-users__header">
        <div className="admin-users__heading">
          <h1>کاربران</h1>
          <p>مدیریت حساب‌های واقعی چارخونه</p>
        </div>
      </header>

      <section className="admin-users__empty" role="status" aria-live="polite">
        <strong>در حال حاضر کاربری در پایگاه چارخونه ثبت نشده است.</strong>
        <p>
          پس از اتصال فهرست به سرویس هویت مستقل چارخونه، حساب‌های واقعی و وضعیت آن‌ها
          در این صفحه نمایش داده می‌شوند.
        </p>
        <small>اطلاعات نمونه در این صفحه نمایش داده نمی‌شود.</small>
      </section>
    </section>
  );
}

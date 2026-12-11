import Link from "next/link";
import { BrandLogo } from "@/components/marketing/BrandLogo";

type OrganizationLoginViewProps = {
  failed?: boolean;
};

export function OrganizationLoginView({ failed = false }: OrganizationLoginViewProps) {
  return (
    <section
      className={["org-login", failed ? "org-login--failed" : ""].filter(Boolean).join(" ")}
      data-node-id={failed ? "793:124" : "792:42"}
      data-name={failed ? "Organization / Login — Failed" : "Organization / Login"}
    >
      <div className="org-login__content">
        <div className="org-login__card">
          <header className="org-login__header">
            <h1>پیش‌نمایش پنل سازمان</h1>
            <p>این صفحه فقط داده‌های نمونه را نشان می‌دهد. ورود واقعی فعال نیست.</p>
          </header>

          <div className="org-login__form"><p className="org-login__message" role="status">نام کاربری، شماره تماس یا رمز عبور وارد نکنید.</p><Link className="org-login__submit" href="/organization">مشاهدهٔ پنل نمونه</Link></div>

          <div className="org-login__divider" />
          <p className="org-login__activation-note">
            دسترسی پنل توسط چارخونه برای مسئول معرفی‌شده سازمان فعال می‌شود.
          </p>
        </div>

        <p className="org-login__footer">چارخونه — پنل سازمان</p>
      </div>

      <aside className="org-login__identity" aria-label="معرفی پنل سازمان">
        <BrandLogo source="login" className="org-login__logo" />
        <h2>پنل سازمان چارخونه</h2>
        <strong>مدیریت پرونده‌ها، کارکنان و عملیات سازمان</strong>
        <p>عملیات واقعی فقط پس از راه‌اندازی دسترسی امن سازمان فعال می‌شود.</p>

        <div className="org-login__security-note">
          <h3>دسترسی امن</h3>
          <p>اطلاعات ورود سازمانی خود را در اختیار دیگران قرار ندهید.</p>
        </div>
      </aside>
    </section>
  );
}

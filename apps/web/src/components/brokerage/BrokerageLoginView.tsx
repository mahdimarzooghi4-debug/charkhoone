import Link from "next/link";
import { BrandLogo } from "@/components/marketing/BrandLogo";

type BrokerageLoginViewProps = {
  failed?: boolean;
};

export function BrokerageLoginView({ failed = false }: BrokerageLoginViewProps) {
  return (
    <section
      className={["brokerage-login", failed ? "brokerage-login--failed" : ""].filter(Boolean).join(" ")}
      data-node-id={failed ? "793:60" : "791:2"}
      data-name={failed ? "Brokerage / Login — Failed" : "Brokerage / Login"}
    >
      <div className="brokerage-login__content">
        <div className="brokerage-login__card">
          <header className="brokerage-login__header">
            <h1>ورود به پنل کارگزاری</h1>
            <p>پنل نمونه بدون ورود و فقط با داده‌های نمایشی.</p>
          </header>

          <div className="brokerage-login__form">
            <p className="brokerage-login__message" role={failed ? "status" : undefined}>
              {failed ? "این فقط نمونهٔ نمایش خطای ورود است؛ هیچ هویتی بررسی نشده است." : "ورود واقعی در این نسخه فعال نیست. اطلاعات ورود سازمانی وارد نکنید."}
            </p>
            <Link href="/brokerage" className="brokerage-login__submit">مشاهدهٔ پنل نمونه</Link>
          </div>

          <div className="brokerage-login__divider" />
          <p className="brokerage-login__activation-note">
            دسترسی واقعی پس از راه‌اندازی ورود سازمانی خواهد بود.
          </p>
        </div>

        <p className="brokerage-login__footer">چارخونه — پنل کارگزاری</p>
      </div>

      <aside className="brokerage-login__identity" aria-label="معرفی پنل کارگزاری">
        <BrandLogo source="login" className="brokerage-login__logo" />
        <h2>پنل کارگزاری چارخونه</h2>
        <strong>مدیریت منابع، سود و عملیات کارگزاری</strong>
        <p>پنل عملیاتی کارگزاری به ورود سازمانی نیاز دارد.</p>

        <div className="brokerage-login__security-note">
          <h3>دسترسی امن</h3>
          <p>اطلاعات ورود سازمانی خود را در اختیار دیگران قرار ندهید.</p>
        </div>
      </aside>
    </section>
  );
}

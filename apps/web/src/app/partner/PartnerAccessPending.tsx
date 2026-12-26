import Link from "next/link";
import { BrandLogo } from "@/components/marketing/BrandLogo";
import styles from "@/app/bank/login/page.module.css";

const titles = { bank: "بانک", brokerage: "کارگزاری", organization: "سازمان" } as const;

export function PartnerAccessPending({kind}:{kind:keyof typeof titles}) {
  const title=titles[kind];
  return <main className={styles.page} dir="rtl">
    <section className={styles.formArea}>
      <div className={styles.loginCard}>
        <header className={styles.headers}>
          <h1>{`ورود به پنل ${title}`}</h1>
          <p>ویژه مدیران و کاربران مجاز {title}</p>
        </header>
        <div className={styles.form}>
          <strong role="status">دسترسی سازمانی هنوز فعال نشده است.</strong>
          <p className={styles.helper}>مدیریت چارخونه پس از معرفی مسئول این نهاد، دسترسی حساب او را فعال می‌کند.</p>
          <Link className={styles.submit} href="/">بازگشت به سایت چارخونه</Link>
        </div>
      </div>
      <p className={styles.footer}>چارخونه</p>
    </section>
    <aside className={styles.identityPanel}>
      <BrandLogo source="login" className={styles.logo}/>
      <h2>پنل {title} چارخونه</h2>
      <p>همراه مالک، حامی مستأجر</p>
    </aside>
  </main>;
}

import Link from "next/link";
import styles from "./page.module.css";

import { BrandLogo } from "@/components/marketing/BrandLogo";
const divider = "/brand/bank-preview-divider.svg";

export default function BankLoginPage() {
  return (
    <main className={styles.page} data-node-id="790:12" data-name="Bank / Login">
      <section className={styles.formArea}>
        <div className={styles.loginCard} data-node-id="790:21" data-name="login-card">
          <header className={styles.headers}>
            <h1 data-node-id="790:22">ورود به پنل بانک</h1>
            <p data-node-id="790:23">پنل نمونه بدون ورود و فقط با داده‌های نمایشی.</p>
          </header>
          <div className={styles.form}>
            <p className={styles.helper}>ورود واقعی در این نسخه فعال نیست. اطلاعات ورود سازمانی وارد نکنید.</p>
            <Link href="/bank" className={styles.submit}>مشاهدهٔ پنل نمونه</Link>
          </div>
          <img className={styles.divider} src={divider} alt="" />
          <p className={styles.accessNote} data-node-id="790:34">دسترسی واقعی پس از راه‌اندازی ورود سازمانی بانک خواهد بود.</p>
        </div>
        <p className={styles.footer} data-node-id="790:35">چارخونه — پنل بانک</p>
      </section>

      <aside className={styles.identityPanel} data-node-id="790:13" data-name="identity-panel">
        <div data-node-id="790:14"><BrandLogo source="login" className={styles.logo} /></div>
        <h2 data-node-id="790:15">پنل بانک چارخونه</h2>
        <p data-node-id="790:16">مدیریت پرونده‌ها و همکاری مالی</p>
        <p data-node-id="790:17">پنل عملیاتی بانک به ورود سازمانی نیاز دارد.</p>
        <section className={styles.securityNote} data-node-id="790:18"><h3 data-node-id="790:19">دسترسی امن</h3><p data-node-id="790:20">اطلاعات ورود سازمانی خود را در اختیار دیگران قرار ندهید.</p></section>
      </aside>
    </main>
  );
}

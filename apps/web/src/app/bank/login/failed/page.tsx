import Link from "next/link";
import styles from "../page.module.css";

const logo = "/brand/dashboard-logo.png";
const divider = "/brand/bank-preview-divider.svg";

export default function BankLoginFailedPage() {
  return (
    <main className={styles.page} data-node-id="793:36" data-name="Bank / Login / Failed">
      <section className={styles.formArea}>
        <div className={styles.loginCard} data-node-id="793:45" data-name="login-card">
          <header className={styles.headers}><h1 data-node-id="793:46">ورود به پنل بانک</h1><p data-node-id="793:47">پنل نمونه بدون ورود و فقط با داده‌های نمایشی.</p></header>
          <div className={styles.form}>
            <p className={styles.helper}>ورود واقعی در این نسخه فعال نیست. اطلاعات ورود سازمانی وارد نکنید.</p>
            <Link href="/bank" className={styles.submit}>مشاهدهٔ پنل نمونه</Link>
          </div>
          <img className={styles.divider} src={divider} alt="" />
          <p className={styles.accessNote} data-node-id="793:58">دسترسی واقعی پس از راه‌اندازی ورود سازمانی بانک خواهد بود.</p>
        </div>
        <p className={styles.footer} data-node-id="793:59">چارخونه — پنل بانک</p>
      </section>

      <aside className={styles.identityPanel} data-node-id="793:37" data-name="identity-panel">
        <img className={styles.logo} src={logo} alt="چارخونه" width={180} height={78} data-node-id="793:38" />
        <h2 data-node-id="793:39">پنل بانک چارخونه</h2><p data-node-id="793:40">مدیریت پرونده‌ها و همکاری مالی</p><p data-node-id="793:41">پنل عملیاتی بانک به ورود سازمانی نیاز دارد.</p>
        <section className={styles.securityNote} data-node-id="793:42"><h3 data-node-id="793:43">دسترسی امن</h3><p data-node-id="793:44">اطلاعات ورود سازمانی خود را در اختیار دیگران قرار ندهید.</p></section>
      </aside>
    </main>
  );
}

import { customerApi, readCustomerDashboard, faCount } from "@/lib/customerPanelApi";
import { redirect } from "next/navigation";
import { UserPanelSidebar } from "@/components/user/UserPanelSidebar";
import styles from "./page.module.css";

async function activateAccount() {
  "use server";
  if (process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED !== "true") return;
  // Same-origin Server Action; the API binds the local record to the validated
  // issuer subject. No mobile, role, or account ID is accepted from the browser.
  const response = await customerApi("/api/v1/mobile/account/activate", "POST");
  if (response?.ok) redirect("/user/home");
  throw new Error("Account activation unavailable");
}

export async function LiveCustomerHome() {
  const { dashboard, unauthorized, needsActivation } = await readCustomerDashboard();
  if (unauthorized) redirect("/login");
  return (
    <main className={styles.page}>
      <section className={styles.mainContent}>
        <header className={styles.headerBar}><div className={styles.headerText}>
          <h1>خانه</h1><p>به چارخونه خوش آمدید</p>
        </div></header>
        {dashboard ? (
          <section className={styles.overviewGrid}>
            <article className={styles.overviewCard}><p className={styles.cardLabel}>قراردادهای اخیر</p>
              <strong className={styles.primaryValue}>{faCount(dashboard.contracts.length)}</strong></article>
            <article className={styles.overviewCard}><p className={styles.cardLabel}>دستورهای باز مرتبط با قرارداد مستأجر</p>
              <strong className={styles.primaryValue}>{faCount(dashboard.payments.length)}</strong></article>
            <article className={styles.overviewCard}><p className={styles.cardLabel}>عضویت چارخونه</p>
              <a className={styles.actionButton} href="/user/contracts/register/plans/membership">مشاهده عضویت‌ها</a></article>
          </section>
        ) : needsActivation ? (
          <article className={styles.overviewCard}>
            <p>برای نخستین ورود، حساب کاربری چارخونه را تکمیل کنید.</p>
            <form action={activateAccount}><button className={styles.actionButton}>فعال‌سازی حساب کاربری</button></form>
          </article>
        ) : (
          <article className={styles.overviewCard} role="status">
            اطلاعات حساب در حال حاضر در دسترس نیست. لطفاً دوباره تلاش کنید.
          </article>
        )}
      </section>
      <UserPanelSidebar live />
    </main>
  );
}

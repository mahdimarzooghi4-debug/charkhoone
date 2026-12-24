import { customerApi, readCustomerDashboard, faCount } from "@/lib/customerPanelApi";
import { ActivateCustomerAccount } from "./ActivateCustomerAccount";
import { UserPanelSidebar } from "@/components/user/UserPanelSidebar";
import styles from "./page.module.css";

async function activateAccount(): Promise<boolean> {
  "use server";
  if (process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED !== "true") return false;
  // Recheck the exact authenticated subject and local-user-not-found response
  // before the idempotent API activation. The browser supplies no data.
  const before = await readCustomerDashboard();
  if (before.dashboard) return true;
  if (!before.needsActivation) return false;
  const response = await customerApi("/api/v1/mobile/account/activate", "POST");
  if (!response?.ok) return false;
  const after = await readCustomerDashboard();
  return after.dashboard !== null;
}

export async function LiveCustomerHome() {
  const { dashboard, state, needsActivation } = await readCustomerDashboard();
  // Do not redirect a still-authenticated OAuth2 proxy session back to login:
  // a rejected application token is not proof that the OTP session ended.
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
            <ActivateCustomerAccount activate={activateAccount} buttonClass={styles.actionButton} />
          </article>
        ) : state === "unauthorized" || state === "missing_token" || state === "malformed_token" ? (
          <article className={styles.overviewCard} role="alert">
            نشست شما برای ورود به پنل پذیرفته نشد. برای تلاش دوباره ابتدا از نشست خارج شوید.
            <a className={styles.actionButton} href="/customer-auth/sign_out?rd=%2Flogin">خروج و ورود مجدد</a>
          </article>
        ) : state === "forbidden" ? (
          <article className={styles.overviewCard} role="alert">
            دسترسی به حساب مجاز نیست. با پشتیبانی چارخونه تماس بگیرید.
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

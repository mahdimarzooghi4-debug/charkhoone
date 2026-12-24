import { customerApi, readCustomerDashboard, readFinancialActivity, readMembershipPurchases } from "@/lib/customerPanelApi";
import { CustomerHomeContent } from "./CustomerHomeContent";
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
  const { dashboard, state, needsActivation, registration } = await readCustomerDashboard();
  // Additional data is requested only after the actual bootstrap was accepted.
  const [financial,membership] = dashboard ? await Promise.all([readFinancialActivity(1),readMembershipPurchases(1)]) : [null,null];
  // Do not redirect a still-authenticated OAuth2 proxy session back to login:
  // a rejected application token is not proof that the OTP session ended.
  return (
    <main className={styles.page}>
      <section className={styles.mainContent}>
        <header className={styles.headerBar}><div className={styles.headerText}>
          <h1>خانه</h1><p>به چارخونه خوش آمدید</p>
        </div></header>
        {dashboard ? (
          <CustomerHomeContent dashboard={dashboard} financial={financial?.activity??null}
            membership={membership?.data??null} registration={registration} />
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

import { headers } from "next/headers";
import { redirect } from "next/navigation";
import { UserPanelSidebar } from "@/components/user/UserPanelSidebar";
import styles from "./page.module.css";

type Dashboard = { contracts: unknown[]; payments: unknown[] };

async function customerApi(path: string, method = "GET"): Promise<Response | null> {
  const token = (await headers()).get("x-forwarded-access-token")?.trim();
  if (!token || !/^[A-Za-z0-9._~-]+$/.test(token)) return null;
  try {
    const base = new URL(process.env.CHARKHOONE_API_BASE_URL ?? "");
    if (!["http:", "https:"].includes(base.protocol) || base.username || base.password ||
        base.pathname !== "/" || base.search || base.hash) return null;
    return await fetch(new URL(path, base), {
      method, headers: { authorization: `Bearer ${token}`, accept: "application/json" },
      cache: "no-store", redirect: "error", signal: AbortSignal.timeout(10000),
    });
  } catch { return null; }
}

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
  const response = await customerApi("/api/v1/mobile/bootstrap");
  if (response?.status === 401) redirect("/login");
  const payload = await response?.json().catch(() => null);
  const dashboard: Dashboard | null = response?.ok && Array.isArray(payload?.contracts) &&
    Array.isArray(payload?.payments) ? payload : null;
  const needsActivation = response?.status === 403 && payload?.code === "local_user_not_found";
  const count = (value: number) => value.toLocaleString("fa-IR");
  return (
    <main className={styles.page}>
      <section className={styles.mainContent}>
        <header className={styles.headerBar}><div className={styles.headerText}>
          <h1>خانه</h1><p>به چارخونه خوش آمدید</p>
        </div></header>
        {dashboard ? (
          <section className={styles.overviewGrid}>
            <article className={styles.overviewCard}><p className={styles.cardLabel}>قراردادهای ثبت‌شده</p>
              <strong className={styles.primaryValue}>{count(dashboard.contracts.length)}</strong></article>
            <article className={styles.overviewCard}><p className={styles.cardLabel}>سوابق پرداخت و دریافت</p>
              <strong className={styles.primaryValue}>{count(dashboard.payments.length)}</strong></article>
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

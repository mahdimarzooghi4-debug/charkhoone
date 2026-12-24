import { redirect } from "next/navigation";
import { readCustomerLoanPlans } from "@/lib/customerPanelApi";
import type { CustomerLoanPlan, RegistrationApplication } from "@/lib/customerPanelData";
import { LoanPlanSelectionForm, LoanPlanDetails } from "./LoanPlanSelectionForm";
import styles from "@/app/user/contracts/page.module.css";

export async function LiveLoanPlans({ registration, selectedPlan }: {
  registration: { application: RegistrationApplication | null } | null; selectedPlan: CustomerLoanPlan | null;
}) {
  const application = registration?.application;
  const selectableId = application?.status === "PlanSelectionPending" && !selectedPlan ? application.creditApplicationId : undefined;
  const result = selectedPlan ? null : await readCustomerLoanPlans(selectableId);
  if (result?.unauthorized) redirect("/login");
  return <>
    <a href="/user/contracts/register">بازگشت به ثبت قرارداد</a>
    <a href="/user/contracts/register/plans/membership">مشاهده طرح‌های عضویت</a>
    {selectedPlan ? <section className={styles.contractCard}>
      <h2>طرح ثبت‌شده در درخواست شما</h2>
      <LoanPlanDetails plan={selectedPlan} />
      <p>این انتخاب، تأیید وام یا پرداخت بانک نیست. وضعیت درخواست را در بخش ثبت قرارداد بررسی کنید.</p>
    </section> : <>
      {!selectableId && <p role="note">طرح‌های عمومی منتشرشده را می‌توانید بررسی کنید. انتخاب و ثبت طرح پس از احراز هویت و رسیدن درخواست به مرحله انتخاب طرح امکان‌پذیر است.</p>}
      <p>حداکثر ۱۰۰ طرح عمومی؛ مبلغ وام، آورده مستأجر و سود ماهانه پس از بررسی معتبر پرونده مشخص می‌شوند.</p>
      {!result?.plans ? <p role="status">فهرست طرح‌ها در دسترس نیست. لطفاً دوباره تلاش کنید.</p> :
        result.plans.length === 0 ? <p className={styles.emptyState}>طرح عمومی منتشرشده‌ای در فهرست موجود نیست.</p> :
        selectableId ? <LoanPlanSelectionForm plans={result.plans} applicationId={selectableId} /> :
        <section className={styles.contractList}>{result.plans.map(plan => <article key={JSON.stringify([plan.planId, plan.version])} className={styles.contractCard}>
          <LoanPlanDetails plan={plan} />
        </article>)}</section>}
    </>}
  </>;
}
